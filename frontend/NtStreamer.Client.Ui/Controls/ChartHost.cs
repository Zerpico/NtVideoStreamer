using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using LiveChartsCore.SkiaSharpView.Avalonia;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Metrics;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>Which palette decides the series colors of a <see cref="ChartHost"/>.</summary>
public enum ChartColorMode
{
    /// <summary>All series share <see cref="ChartHost.Color"/>.</summary>
    Single,

    /// <summary>Network rx/tx colors (<see cref="NetworkPalette"/>).</summary>
    Network,

    /// <summary>Pipeline stage colors (<see cref="StagePalette"/>).</summary>
    Stage,

    /// <summary>GPU engine colors (<see cref="GpuPalette"/>).</summary>
    Gpu,
}

/// <summary>
/// A self-contained chart: takes the time series from <see cref="Points"/> and draws it on an inner
/// <see cref="CartesianChart"/> with <see cref="ChartRenderer"/>. The rendering lifecycle (first render when
/// attached, incremental update when <see cref="Points"/> changes, release when detached) lives here, so
/// pages only bind data.
/// </summary>
public sealed class ChartHost : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<ChartPoint>?> PointsProperty =
        AvaloniaProperty.Register<ChartHost, IReadOnlyList<ChartPoint>?>(nameof(Points));

    public static readonly StyledProperty<AxisScale> ScaleProperty =
        AvaloniaProperty.Register<ChartHost, AxisScale>(nameof(Scale));

    /// <summary>Series color used when <see cref="ColorMode"/> is <see cref="ChartColorMode.Single"/>.</summary>
    public static readonly StyledProperty<string> ColorProperty =
        AvaloniaProperty.Register<ChartHost, string>(nameof(Color), AppPalette.Gray);

    public static readonly StyledProperty<ChartColorMode> ColorModeProperty =
        AvaloniaProperty.Register<ChartHost, ChartColorMode>(nameof(ColorMode));

    private readonly CartesianChart _chart = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    private bool _attached;

    public ChartHost()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _chart;
    }

    public IReadOnlyList<ChartPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public AxisScale Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    public string Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public ChartColorMode ColorMode
    {
        get => GetValue(ColorModeProperty);
        set => SetValue(ColorModeProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Render();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;

        // Release the rendered points while the page is not shown.
        ChartRenderer.Clear(_chart);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PointsProperty ||
            change.Property == ScaleProperty ||
            change.Property == ColorProperty ||
            change.Property == ColorModeProperty)
        {
            Render();
        }
    }

    private void Render()
    {
        if (!_attached)
            return;

        ChartRenderer.Render(_chart, Points ?? [], ResolveColor, Scale);
    }

    private string ResolveColor(string series) => ColorMode switch
    {
        ChartColorMode.Network => NetworkPalette.ColorOf(series),
        ChartColorMode.Stage => StagePalette.ColorOf(series),
        ChartColorMode.Gpu => GpuPalette.ColorOf(series),
        _ => Color,
    };
}
