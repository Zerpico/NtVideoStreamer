using NtStreamer.Frontend.Shared.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Models;

/// <summary>
/// Одна точка временного ряда для графиков AntDesign.Charts. Поля соответствуют
/// XField/YField/SeriesField конфигурации графика.
/// </summary>
public sealed class ChartPoint
{
    /// <summary>Числовой X (epoch, мс). Стабильный идентификатор точки во времени — по нему g2plot
    /// двигает точку при сдвиге окна, а не перерисовывает весь ряд.</summary>
    public required long Ts { get; init; }

    /// <summary>Читаемая метка времени (для тултипа).</summary>
    public required string Time { get; init; }

    public required double Value { get; init; }
    public required string Series { get; init; }
}

/// <summary>
/// Клиентский буфер истории метрик за скользящее окно (по умолчанию ~30с при поллинге 1с).
/// Сервер отдаёт только текущий снимок; историю для «графиков за 30 секунд» копим здесь на каждый
/// тик поллинга. Кольцевое поведение — старые точки за пределами окна отбрасываются.
///
/// Данные раскладываются по трём осям:
/// <list type="bullet">
/// <item>сервер: суммарный битрейт и число подписчиков;</item>
/// <item>канал → трек → стадия: битрейт каждой стадии конвейера (мульти-серия на графике трека).</item>
/// </list>
/// Исчезнувшие каналы вычищаются, чтобы буфер не рос бесконечно.
/// </summary>
public sealed class MetricsHistory
{
    private readonly int _capacity;

    // Серверные ряды.
    private readonly RingSeries _serverBitrate;
    private readonly RingSeries _serverSubscribers;

    // channelPath → (trackIndex → (stage → ряды битрейта и латентности)).
    private readonly Dictionary<string, Dictionary<int, Dictionary<MetricsStage, StageSeries>>> _channelTrackStage = new();

    public MetricsHistory(int capacity = 30)
    {
        _capacity = Math.Max(2, capacity);
        _serverBitrate = new RingSeries(_capacity);
        _serverSubscribers = new RingSeries(_capacity);
    }

    /// <summary>Добавить точку по серверному снимку. Вызывается на каждый тик поллинга.</summary>
    public void Append(ServerMetricsResponse metrics)
    {
        // Числовой X (epoch мс) — стабильный идентификатор точки во времени.
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Битрейт храним в мегабитах/с — читаемая величина для оси графика.
        _serverBitrate.Add(ts, FormatHelpers.ToMbps(metrics.TotalBitrate));
        _serverSubscribers.Add(ts, metrics.TotalSubscribers);

        var alive = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in metrics.Channels)
        {
            alive.Add(channel.ChannelPath);
            var tracks = GetOrAddChannel(channel.ChannelPath);

            var aliveTracks = new HashSet<int>();
            foreach (var track in channel.Tracks)
            {
                aliveTracks.Add(track.TrackIndex);
                if (!tracks.TryGetValue(track.TrackIndex, out var stages))
                {
                    stages = new Dictionary<MetricsStage, StageSeries>();
                    tracks[track.TrackIndex] = stages;
                }

                var aliveStages = new HashSet<MetricsStage>();
                foreach (var stage in track.Stages)
                {
                    aliveStages.Add(stage.Stage);
                    if (!stages.TryGetValue(stage.Stage, out var series))
                    {
                        series = new StageSeries(_capacity);
                        stages[stage.Stage] = series;
                    }
                    series.Bitrate.Add(ts, FormatHelpers.ToMbps(stage.Bitrate));
                    series.Latency.Add(ts, stage.AvgDuration.TotalMilliseconds);
                }

                // Вычистить стадии, исчезнувшие из снимка (напр. выключили транскодирование →
                // decode/encode больше не приходят). Иначе их старые точки «висели» бы на графике.
                PruneMissing(stages, aliveStages);
            }

            // Вычистить треки, исчезнувшие из снимка.
            PruneMissing(tracks, aliveTracks);
        }

        // Вычистить каналы, которых больше нет в снимке.
        PruneMissing(_channelTrackStage, alive);
    }

    private static void PruneMissing<TKey, TValue>(Dictionary<TKey, TValue> map, ISet<TKey> alive)
        where TKey : notnull
    {
        if (map.Count == alive.Count)
            return;
        List<TKey>? dead = null;
        foreach (var key in map.Keys)
            if (!alive.Contains(key))
                (dead ??= new()).Add(key);
        if (dead != null)
            foreach (var key in dead)
                map.Remove(key);
    }

    /// <summary>Серверный битрейт за окно — одна серия.</summary>
    public IReadOnlyList<ChartPoint> ServerBitrate() => _serverBitrate.ToPoints("bitrate");

    /// <summary>Число подписчиков за окно — одна серия.</summary>
    public IReadOnlyList<ChartPoint> ServerSubscribers() => _serverSubscribers.ToPoints("subscribers");

    /// <summary>
    /// Битрейт трека за окно (Mbps), мульти-серия по стадиям (source/decode/encode/channel).
    /// Пустой список, если по каналу/треку ещё нет истории.
    /// </summary>
    public IReadOnlyList<ChartPoint> TrackStageBitrate(string channelPath, int trackIndex) =>
        TrackStage(channelPath, trackIndex, static s => s.Bitrate);

    /// <summary>
    /// Латентность трека за окно (мс), мульти-серия по стадиям. Показывает, сколько тратит каждая
    /// стадия конвейера (чтение/декод/энкод/раздача) — приоритетная метрика диагностики.
    /// </summary>
    public IReadOnlyList<ChartPoint> TrackStageLatency(string channelPath, int trackIndex) =>
        TrackStage(channelPath, trackIndex, static s => s.Latency);

    private IReadOnlyList<ChartPoint> TrackStage(
        string channelPath, int trackIndex, Func<StageSeries, RingSeries> pick)
    {
        if (!_channelTrackStage.TryGetValue(channelPath, out var tracks) ||
            !tracks.TryGetValue(trackIndex, out var stages))
            return Array.Empty<ChartPoint>();

        var result = new List<ChartPoint>();
        foreach (var (stage, series) in stages)
            result.AddRange(pick(series).ToPoints(StagePalette.SeriesName(stage)));
        return result;
    }

    private Dictionary<int, Dictionary<MetricsStage, StageSeries>> GetOrAddChannel(string channelPath)
    {
        if (!_channelTrackStage.TryGetValue(channelPath, out var tracks))
        {
            tracks = new Dictionary<int, Dictionary<MetricsStage, StageSeries>>();
            _channelTrackStage[channelPath] = tracks;
        }
        return tracks;
    }

    /// <summary>Пара рядов одной стадии: битрейт (Mbps) и латентность (мс) во времени.</summary>
    private sealed class StageSeries
    {
        public StageSeries(int capacity)
        {
            Bitrate = new RingSeries(capacity);
            Latency = new RingSeries(capacity);
        }

        public RingSeries Bitrate { get; }
        public RingSeries Latency { get; }
    }

    /// <summary>Кольцевой буфер точек (числовой ts + значение) одной серии.</summary>
    private sealed class RingSeries
    {
        private readonly int _capacity;
        private readonly Queue<(long Ts, double Value)> _points;

        public RingSeries(int capacity)
        {
            _capacity = capacity;
            _points = new Queue<(long, double)>(capacity);
        }

        public void Add(long ts, double value)
        {
            if (_points.Count >= _capacity)
                _points.Dequeue();
            _points.Enqueue((ts, value));
        }

        public IReadOnlyList<ChartPoint> ToPoints(string series)
        {
            var list = new List<ChartPoint>(_points.Count);
            foreach (var (ts, value) in _points)
                list.Add(new ChartPoint
                {
                    Ts = ts,
                    Time = DateTimeOffset.FromUnixTimeMilliseconds(ts).LocalDateTime.ToString("HH:mm:ss"),
                    Value = value,
                    Series = series
                });
            return list;
        }
    }
}
