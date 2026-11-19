using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Avalonia;
using LiveChartsCore.SkiaSharpView.Painting;
using NtStreamer.Client.Core.Models.Metrics;
using SkiaSharp;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>Vertical axis policy of a chart.</summary>
public enum AxisScale
{
    /// <summary>Let LiveCharts fit the data automatically.</summary>
    Fit,

    /// <summary>Fixed 0..100 (percentages).</summary>
    Percent,
}

/// <summary>
/// Draws time series (<see cref="ChartPoint"/>) on a LiveCharts2 <see cref="CartesianChart"/>. One line per
/// series; the color of each series is decided by the caller (palettes in Core). X values are
/// <see cref="DateTimePoint"/> (mapped to ticks) so the bottom <see cref="DateTimeAxis"/> renders time ticks.
/// </summary>
/// <remarks>
/// State is kept per chart (<see cref="ConditionalWeakTable{TKey,TValue}"/>): the series collection and the
/// axes are created once and then mutated in place. Points are added/removed incrementally (never by
/// replacing the whole <see cref="ObservableCollection{T}"/>), so LiveCharts animates the line smoothly
/// instead of restarting the whole series. Legends are hidden on purpose (they overlap the lines); the
/// built-in hover tooltip shows one point per series at the hovered time
/// (<see cref="FindingStrategy.CompareOnlyXTakeClosest"/>).
/// </remarks>
public static class ChartRenderer
{
    private sealed class SeriesState
    {
        public required LineSeries<DateTimePoint> Series { get; init; }

        public required ObservableCollection<DateTimePoint> Values { get; init; }

        /// <summary>Epoch-ms of every point in <see cref="Values"/>, kept to diff new data cheaply.</summary>
        public readonly List<long> Ts = new();
    }

    private sealed class State
    {
        public readonly ObservableCollection<ISeries> Series = new();

        public readonly Dictionary<string, SeriesState> Map = new(StringComparer.Ordinal);

        // Переиспользуемая группировка: графики перерисовываются раз в секунду,
        // LINQ GroupBy на каждый тик давал лишние списки и словари.
        public readonly Dictionary<string, List<ChartPoint>> Groups = new(StringComparer.Ordinal);
        public readonly List<string> GroupOrder = new();

        public DateTimeAxis? XAxis;
        public Axis? YAxis;
        public bool Initialized;

        /// <summary>Current responsive mode; axes are recreated only when it changes.</summary>
        public bool Compact;

        public long? LastMinTs;
        public long? LastMaxTs;
    }

    private static readonly ConditionalWeakTable<CartesianChart, State> States = new();

    /// <summary>Point add/remove + axis slide speed. Short enough to feel live at a 1s polling interval.</summary>
    private static readonly TimeSpan Animations = TimeSpan.FromMilliseconds(300);

    /// <summary>Time step of the bottom axis. 10s over a 30-60s ring keeps labels readable even
    /// in a half-width card; the tooltip still shows exact seconds.</summary>
    private static readonly TimeSpan TimeUnit = TimeSpan.FromSeconds(10);

    /// <summary>Wider step for narrow cards: 15s gives 2-4 labels per 30-60s window.</summary>
    private static readonly TimeSpan CompactTimeUnit = TimeSpan.FromSeconds(15);

    /// <summary>Card width below which the compact labels are used.</summary>
    private const double CompactChartWidth = 420;

    /// <summary>LiveCharts default is 16; it is too large for the small cards of the pages.</summary>
    private const double NormalTextSize = 12;
    private const double CompactTextSize = 9.5;

    public static void Render(
        CartesianChart chart,
        IReadOnlyList<ChartPoint> points,
        Func<string, string> colorOf,
        AxisScale scale = AxisScale.Fit)
    {
        var state = States.GetOrCreateValue(chart);
        EnsureInitialized(chart, state);
        ApplyResponsive(chart, state, chart.Bounds.Width);

        // Порядок первого появления сохраняем: от него зависит порядок цветов.
        foreach (List<ChartPoint> list in state.Groups.Values)
            list.Clear();
        state.GroupOrder.Clear();

        foreach (ChartPoint point in points)
        {
            if (!state.Groups.TryGetValue(point.Series, out List<ChartPoint>? list))
            {
                list = new List<ChartPoint>();
                state.Groups[point.Series] = list;
            }

            // Списки очищены выше, поэтому count == 0 значит «первая точка серии в этом тике».
            // Раньше имя добавлялось только при создании списка, и на втором тике GroupOrder
            // оставался пустым: RemoveMissingSeries удалял все серии, и график пропадал.
            if (list.Count == 0)
                state.GroupOrder.Add(point.Series);

            list.Add(point);
        }

        RemoveMissingSeries(state, state.GroupOrder);

        if (state.GroupOrder.Count == 0)
        {
            SetXAxisBounds(state, null, null);
            return;
        }

        long minTs = long.MaxValue, maxTs = long.MinValue;

        foreach (string name in state.GroupOrder)
        {
            List<ChartPoint> items = state.Groups[name];

            if (!state.Map.TryGetValue(name, out var seriesState))
            {
                seriesState = CreateSeries(name, colorOf(name));
                state.Map[name] = seriesState;
                state.Series.Add(seriesState.Series);
            }

            SyncPoints(seriesState, items);

            minTs = Math.Min(minTs, items[0].Ts);
            maxTs = Math.Max(maxTs, items[^1].Ts);
        }

        SetXAxisBounds(state, minTs, maxTs);

        // Y: fixed for percentages, auto-scaled otherwise.
        if (scale == AxisScale.Percent)
        {
            state.YAxis!.MinLimit = 0;
            state.YAxis.MaxLimit = 100;
        }
        else
        {
            state.YAxis!.MinLimit = null;
            state.YAxis.MaxLimit = null;
        }
    }

    /// <summary>
    /// Remove all chart content. Call when the chart is hidden for good to release the rendered points,
    /// or when it switches what it shows (e.g. latency → bitrate) so the old scale does not linger;
    /// the next <see cref="Render"/> rebuilds everything from the history.
    /// </summary>
    public static void Clear(CartesianChart chart)
    {
        if (!States.TryGetValue(chart, out var state))
            return;

        state.Map.Clear();
        state.Series.Clear();

        if (state.XAxis is not null)
            SetXAxisBounds(state, null, null);
        if (state.YAxis is not null)
        {
            state.YAxis.MinLimit = null;
            state.YAxis.MaxLimit = null;
        }
    }

    private static void EnsureInitialized(CartesianChart chart, State state)
    {
        if (state.Initialized)
            return;

        state.Initialized = true;

        state.XAxis = CreateXAxis(TimeUnit, NormalTextSize);
        state.YAxis = new Axis { TextSize = NormalTextSize };

        chart.AnimationsSpeed = Animations;
        chart.LegendPosition = LegendPosition.Hidden;
        chart.TooltipPosition = TooltipPosition.Top;

        // CompareOnlyXTakeClosest shows a tooltip entry per series at the hovered X, but when a
        // series' hover areas overlap (their width is the axis UnitWidth, much larger than the point
        // spacing) it keeps the closest point only, so one line never yields several tooltip rows.
        chart.FindingStrategy = FindingStrategy.CompareOnlyXTakeClosest;

        chart.XAxes = new[] { state.XAxis };
        chart.YAxes = new[] { state.YAxis };
        chart.Series = state.Series;

        // Charts are built before layout: the first usable width arrives here.
        chart.SizeChanged += (_, e) => ApplyResponsive(chart, state, e.NewSize.Width);
    }

    private static DateTimeAxis CreateXAxis(TimeSpan unit, double textSize) =>
        new(unit, t => t.ToString("HH:mm:ss"))
        {
            TextSize = textSize,
            LabelsDensity = 0.75f
        };

    /// <summary>
    /// Picks label size and step for the current card width. The default 16px labels and 5s step
    /// overlap on a phone; a narrow chart gets a 15s step and a smaller font.
    /// </summary>
    private static void ApplyResponsive(CartesianChart chart, State state, double width)
    {
        bool compact = width > 0 && width < CompactChartWidth;
        if (state.YAxis is { } yAxis)
            yAxis.TextSize = compact ? CompactTextSize : NormalTextSize;

        if (state.XAxis is { } xAxis && state.Compact == compact)
        {
            xAxis.TextSize = compact ? CompactTextSize : NormalTextSize;
            return;
        }

        state.Compact = compact;
        state.XAxis = CreateXAxis(
            compact ? CompactTimeUnit : TimeUnit,
            compact ? CompactTextSize : NormalTextSize);

        chart.XAxes = new[] { state.XAxis };
        SetXAxisBounds(state, state.LastMinTs, state.LastMaxTs);
    }

    private static void RemoveMissingSeries(State state, IEnumerable<string> alive)
    {
        var aliveSet = new HashSet<string>(alive, StringComparer.Ordinal);
        var dead = state.Map.Keys.Where(k => !aliveSet.Contains(k)).ToList();

        foreach (var name in dead)
        {
            state.Series.Remove(state.Map[name].Series);
            state.Map.Remove(name);
        }
    }

    private static SeriesState CreateSeries(string name, string hexColor)
    {
        var values = new ObservableCollection<DateTimePoint>();
        var color = SKColor.Parse(hexColor);

        var series = new LineSeries<DateTimePoint>
        {
            Name = name,
            Values = values,
            Stroke = new SolidColorPaint(color, 2),
            Fill = null,
            GeometrySize = 0,
            LineSmoothness = 0,
        };

        return new SeriesState { Series = series, Values = values };
    }

    /// <summary>
    /// Diff the incoming (ascending) points against the rendered ones: drop points that fell out of the
    /// history ring on the left, append the new ones on the right. Touching only the ends keeps the
    /// LiveCharts animation continuous.
    /// </summary>
    private static void SyncPoints(SeriesState state, List<ChartPoint> items)
    {
        var values = state.Values;
        var ts = state.Ts;

        var firstTs = items[0].Ts;
        while (ts.Count > 0 && ts[0] < firstTs)
        {
            ts.RemoveAt(0);
            values.RemoveAt(0);
        }

        var lastTs = ts.Count > 0 ? ts[^1] : long.MinValue;
        foreach (var point in items)
        {
            if (point.Ts <= lastTs)
                continue;

            ts.Add(point.Ts);
            values.Add(new DateTimePoint(FromUnixMs(point.Ts), point.Value));
            lastTs = point.Ts;
        }
    }

    private static void SetXAxisBounds(State state, long? minTs, long? maxTs)
    {
        state.LastMinTs = minTs;
        state.LastMaxTs = maxTs;

        if (state.XAxis is null)
            return;

        if (minTs is null || maxTs is null || maxTs <= minTs)
        {
            state.XAxis.MinLimit = null;
            state.XAxis.MaxLimit = null;
            return;
        }

        state.XAxis.MinLimit = FromUnixMs(minTs.Value).Ticks;
        state.XAxis.MaxLimit = FromUnixMs(maxTs.Value).Ticks;
    }

    private static DateTime FromUnixMs(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;
}
