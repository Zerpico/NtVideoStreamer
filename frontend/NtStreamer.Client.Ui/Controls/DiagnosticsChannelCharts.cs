using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NtStreamer.Client.Core.Models.Metrics;
using LiveChartsCore.SkiaSharpView.Avalonia;
using NtStreamer.Client.Ui.Converters;
using NtStreamer.Client.Core.Helpers;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Charts of one expanded diagnostics channel: for every track a header and a multi-series plot by
/// pipeline stage (latency or bitrate, see <see cref="ChartMode"/> on the row).
/// The number of tracks can change, so the plot controls are (re)built only when the set of tracks
/// changes; on every metrics tick the headers and the plot <b>data</b> are updated in place.
/// </summary>
public sealed class DiagnosticsChannelCharts : UserControl
{
    public static readonly StyledProperty<DiagnosticsChannelRow?> RowProperty =
        AvaloniaProperty.Register<DiagnosticsChannelCharts, DiagnosticsChannelRow?>(nameof(Row));

    private readonly StackPanel _root = new() { Spacing = 12 };
    private readonly List<TrackView> _views = new();
    private readonly Dictionary<int, PipelineTrackRow> _tracksByIndex = new();
    private DiagnosticsChannelRow? _row;
    private string _structure = "";
    private ChartMode? _renderedMode;

    public DiagnosticsChannelCharts()
    {
        Content = _root;
    }

    public DiagnosticsChannelRow? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == RowProperty)
        {
            Attach(change.GetNewValue<DiagnosticsChannelRow?>());
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(Row);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (TrackView view in _views)
        {
            ChartRenderer.Clear(view.Plot);
        }

        Detach();
        base.OnDetachedFromVisualTree(e);
    }

    private void Attach(DiagnosticsChannelRow? row)
    {
        if (ReferenceEquals(_row, row))
        {
            return;
        }

        Detach();
        _row = row;
        if (_row is not null)
        {
            _row.PropertyChanged += OnRowChanged;
        }

        Update();
    }

    private void Detach()
    {
        if (_row is not null)
        {
            _row.PropertyChanged -= OnRowChanged;
        }

        _row = null;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DiagnosticsChannelRow.Tracks)
            or nameof(DiagnosticsChannelRow.Mode)
            or nameof(DiagnosticsChannelRow.IsExpanded))
        {
            Update();
        }
    }

    private void Update()
    {
        if (_row is null || !_row.IsExpanded)
        {
            ClearStructure();
            return;
        }

        // Tracks пересобираются на каждый detail-тик, поэтому сравниваем структуру по индексам,
        // а не ссылку: иначе CartesianChart пересоздавался бы каждую секунду и не успевал отрисоваться.
        IReadOnlyList<PipelineTrackRow> tracks = _row.Tracks;
        var signature = string.Join(",", tracks.Select(t => t.TrackIndex));
        if (signature != _structure)
        {
            _structure = signature;
            _renderedMode = null;
            RebuildStructure(tracks);
        }

        // PipelineTrackRow пересобирается на каждый detail-тик: обновляем карту,
        // иначе заголовки (размеры/fps/ошибки) останутся с первого тика.
        _tracksByIndex.Clear();
        foreach (PipelineTrackRow track in tracks)
            _tracksByIndex[track.TrackIndex] = track;

        // Switching latency <-> bitrate changes the Y scale a lot; let it be recomputed once.
        if (_renderedMode != _row.Mode)
        {
            _renderedMode = _row.Mode;
            foreach (TrackView view in _views)
            {
                ChartRenderer.Clear(view.Plot);
            }
        }

        foreach (TrackView view in _views)
        {
            if (!_tracksByIndex.TryGetValue(view.TrackIndex, out PipelineTrackRow? track))
                continue;

            view.Type.Text = track.Type;
            view.Codec.Text = track.Codec.ToString();
            view.Details.Text = track.Details;
            view.Errors.Text = track.Errors > 0 ? $"ошибки: {track.Errors}" : "";
            view.Errors.IsVisible = track.Errors > 0;

            RenderTrack(view, track);
        }
    }

    private void ClearStructure()
    {
        if (_views.Count == 0 && _structure.Length == 0)
        {
            return;
        }

        foreach (TrackView view in _views)
        {
            ChartRenderer.Clear(view.Plot);
        }

        _root.Children.Clear();
        _views.Clear();
        _tracksByIndex.Clear();
        _structure = "";
        _renderedMode = null;
    }

    private void RebuildStructure(IReadOnlyList<PipelineTrackRow> tracks)
    {
        _root.Children.Clear();
        _views.Clear();
        _tracksByIndex.Clear();

        foreach (PipelineTrackRow track in tracks)
        {
            var type = new TextBlock { FontWeight = FontWeight.SemiBold };
            var typeBadge = new Border();
            typeBadge.Classes.Add("track-badge");
            typeBadge.Classes.Add(TrackTypeVisual.ClassOf(track.MediaType));
            typeBadge.Child = type;

            TextBlock codec = Caption("");
            TextBlock details = Caption("");
            TextBlock errors = Caption("");

            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(typeBadge);
            header.Children.Add(codec);
            header.Children.Add(details);
            header.Children.Add(errors);

            var plot = new CartesianChart { Height = 200 };

            var block = new StackPanel { Spacing = 4 };
            block.Children.Add(header);
            block.Children.Add(plot);
            _root.Children.Add(block);

            _views.Add(new TrackView
            {
                TrackIndex = track.TrackIndex,
                Type = type,
                Codec = codec,
                Details = details,
                Errors = errors,
                Plot = plot
            });
        }
    }

    private void RenderTrack(TrackView view, PipelineTrackRow track)
    {
        if (_row?.History is not { } history)
        {
            return;
        }

        IReadOnlyList<ChartPoint> data = _row.Mode == ChartMode.Latency
            ? history.TrackStageLatency(_row.Path, track.TrackIndex)
            : history.TrackStageBitrate(_row.Path, track.TrackIndex);

        ChartRenderer.Render(view.Plot, data, StagePalette.ColorOf);
    }

    private static TextBlock Caption(string text)
    {
        var block = new TextBlock { Text = text };
        block.Classes.Add("caption");
        return block;
    }

    private sealed class TrackView
    {
        public required int TrackIndex { get; init; }

        public required TextBlock Type { get; init; }

        public required TextBlock Codec { get; init; }

        public required TextBlock Details { get; init; }

        public required TextBlock Errors { get; init; }

        public required CartesianChart Plot { get; init; }
    }
}
