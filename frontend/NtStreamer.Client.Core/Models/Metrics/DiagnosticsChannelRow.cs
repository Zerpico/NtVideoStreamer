using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>Строка диагностики: лёгкая summary обновляется всегда, detail — пока карточка раскрыта.</summary>
public sealed partial class DiagnosticsChannelRow : ObservableObject
{
    private ChannelMetricsSummaryResponse? _summary;
    private ChannelMetricsResponse? _detail;
    private ChannelMetricsResponse _metrics = new();
    private IReadOnlyList<PipelineTrackRow> _tracks = Array.Empty<PipelineTrackRow>();

    /// <summary>История метрик сервера — источник точек графиков pipeline.</summary>
    public MetricsHistory? History { get; set; }

    /// <summary>Режим графиков pipeline (задаёт VM).</summary>
    public ChartMode Mode { get; private set; } = ChartMode.Latency;

    [ObservableProperty] public partial bool IsExpanded { get; set; }

    /// <summary>Подробная модель для раскрытой карточки; в свёрнутом состоянии содержит summary-поля.</summary>
    public ChannelMetricsResponse Metrics => _metrics;

    public string Path => _summary?.ChannelPath ?? _metrics.ChannelPath;

    public string Bitrate => FormatHelpers.FormatBitrate(_summary?.TotalBitrate ?? _metrics.TotalBitrate);

    public int SubscriberCount => _summary?.SubscriberCount ?? _metrics.Subscribers.Count;

    public string Protocols
    {
        get
        {
            IReadOnlyDictionary<StreamTransport, int>? byProtocol = _summary?.SubscribersByProtocol
                ?? _metrics.SubscribersByProtocol;
            return byProtocol.Count > 0
                ? string.Join(", ", byProtocol.Select(kv => $"{kv.Key}: {kv.Value}"))
                : "-";
        }
    }

    /// <summary>Треки и стадии доступны только после получения ChannelDetail.</summary>
    /// <remarks>Массив пересобирается только при новом detail, а не на каждое чтение в UI.</remarks>
    public IReadOnlyList<PipelineTrackRow> Tracks => _tracks;

    public void UpdateSummary(ChannelMetricsSummaryResponse summary)
    {
        _summary = summary;
        if (_detail is null)
        {
            _metrics = CreateSummaryMetrics(summary);
        }
        else
        {
            // Summary is cheaper and can arrive while a detail subscription is active.
            _detail.TotalBitrate = summary.TotalBitrate;
            _detail.SourceReconnects = summary.SourceReconnects;
            _detail.SubscribersByProtocol = summary.SubscribersByProtocol;
            _metrics = _detail;
        }

        NotifyMetricsChanged();
    }

    public void UpdateDetail(ChannelMetricsResponse detail)
    {
        _detail = detail;
        _metrics = detail;
        _tracks = BuildTracks();
        NotifyMetricsChanged();
    }

    public void ClearDetail()
    {
        _detail = null;
        _metrics = _summary is null ? new ChannelMetricsResponse() : CreateSummaryMetrics(_summary);
        _tracks = Array.Empty<PipelineTrackRow>();
        NotifyMetricsChanged();
    }

    private IReadOnlyList<PipelineTrackRow> BuildTracks() =>
        _detail?.Tracks.Select(BuildTrack).ToArray() ?? Array.Empty<PipelineTrackRow>();

    public void UpdateMode(ChartMode mode)
    {
        Mode = mode;
        OnPropertyChanged(nameof(Mode));
    }

    private void NotifyMetricsChanged()
    {
        OnPropertyChanged(nameof(Metrics));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(Bitrate));
        OnPropertyChanged(nameof(SubscriberCount));
        OnPropertyChanged(nameof(Protocols));
        OnPropertyChanged(nameof(Tracks));
    }

    private static ChannelMetricsResponse CreateSummaryMetrics(ChannelMetricsSummaryResponse summary) => new()
    {
        ChannelPath = summary.ChannelPath,
        TotalBitrate = summary.TotalBitrate,
        SourceReconnects = summary.SourceReconnects,
        SubscribersByProtocol = summary.SubscribersByProtocol
    };

    private static PipelineTrackRow BuildTrack(TrackMetricsResponse track) => new(
        track.TrackIndex,
        track.MediaType,
        TypeLabel(track),
        track.Codec,
        Details(track),
        track.Stages.Sum(stage => stage.Errors));

    private static string TypeLabel(TrackMetricsResponse track) => track switch
    {
        VideoTrackMetricsResponse => "Видео",
        AudioTrackMetricsResponse => "Аудио",
        _ => "Трек"
    };

    private static string Details(TrackMetricsResponse track) => track switch
    {
        VideoTrackMetricsResponse video => FormatHelpers.FormatVideoDetails(video.Width, video.Height, video.FrameRate),
        AudioTrackMetricsResponse audio => FormatHelpers.FormatAudioDetails(audio.SampleRate, audio.Channels),
        _ => string.Empty
    };
}
