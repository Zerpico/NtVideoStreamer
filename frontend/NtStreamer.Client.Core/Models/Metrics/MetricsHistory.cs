using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>
/// Клиентский буфер истории диагностики за скользящее окно (по умолчанию около 30 снимков).
/// Сервер отдаёт snapshots по SignalR, историю для графиков копим здесь; старые точки
/// за пределами окна отбрасываются. Раскладка: сервер (битрейт, подписчики) и
/// канал -> трек -> стадия (битрейт/латентность каждой стадии конвейера).
/// Исчезнувшие каналы, треки и стадии вычищаются, чтобы буфер не рос.
/// </summary>
public sealed class MetricsHistory
{
    private readonly int _capacity;

    // Серверные ряды.
    private readonly RingSeries _serverBitrate;
    private readonly RingSeries _serverSubscribers;

    // channelPath -> (trackIndex -> (stage -> ряды битрейта и латентности)).
    private readonly Dictionary<string, Dictionary<int, Dictionary<MetricsStage, StageSeries>>> _channelTrackStage = new();

    public MetricsHistory(int capacity = 30)
    {
        _capacity = Math.Max(2, capacity);
        _serverBitrate = new RingSeries(_capacity);
        _serverSubscribers = new RingSeries(_capacity);
    }

    /// <summary>Добавить историю из REST-снимка совместимости.</summary>
    public void Append(ServerMetricsResponse metrics)
    {
        long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        AppendServerTotals(ts, metrics.TotalBitrate, metrics.TotalSubscribers);

        var alive = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in metrics.Channels)
        {
            alive.Add(channel.ChannelPath);
            AppendChannelDetail(channel, ts);
        }

        // Вычистить каналы, которых больше нет в снимке.
        PruneMissing(_channelTrackStage, alive);
    }

    /// <summary>Добавить серверные точки и удалить историю исчезнувших каналов по summary snapshot.</summary>
    public void AppendSummary(ChannelsSummaryResponse summary, DateTimeOffset capturedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(summary);
        long ts = capturedAtUtc.ToUnixTimeMilliseconds();
        AppendServerTotals(ts, summary.TotalBitrate, summary.TotalSubscribers);

        var alive = summary.Channels.Select(channel => channel.ChannelPath).ToHashSet(StringComparer.Ordinal);
        PruneMissing(_channelTrackStage, alive);
    }

    /// <summary>Добавить detail-снимок одного канала; X для графиков берётся с сервера.</summary>
    public void AppendChannelDetail(ChannelMetricsResponse channel, DateTimeOffset capturedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(channel);
        AppendChannelDetail(channel, capturedAtUtc.ToUnixTimeMilliseconds());
    }

    private void AppendServerTotals(long timestamp, double bitrate, int subscribers)
    {
        _serverBitrate.Add(timestamp, FormatHelpers.ToMbps(bitrate));
        _serverSubscribers.Add(timestamp, subscribers);
    }

    private void AppendChannelDetail(ChannelMetricsResponse channel, long timestamp)
    {
        var tracks = GetOrAddChannel(channel.ChannelPath);
        var aliveTracks = new HashSet<int>();
        foreach (TrackMetricsResponse track in channel.Tracks)
        {
            aliveTracks.Add(track.TrackIndex);
            if (!tracks.TryGetValue(track.TrackIndex, out var stages))
            {
                stages = new Dictionary<MetricsStage, StageSeries>();
                tracks[track.TrackIndex] = stages;
            }

            var aliveStages = new HashSet<MetricsStage>();
            foreach (StageMetricsResponse stage in track.Stages)
            {
                aliveStages.Add(stage.Stage);
                if (!stages.TryGetValue(stage.Stage, out var series))
                {
                    series = new StageSeries(_capacity);
                    stages[stage.Stage] = series;
                }

                series.Bitrate.Add(timestamp, FormatHelpers.ToMbps(stage.Bitrate));
                series.Latency.Add(timestamp, stage.AvgDuration.TotalMilliseconds);
            }

            PruneMissing(stages, aliveStages);
        }

        PruneMissing(tracks, aliveTracks);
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

    /// <summary>Сбросить все ряды (например, когда страница скрыта) - освобождает память.</summary>
    public void Clear()
    {
        _serverBitrate.Clear();
        _serverSubscribers.Clear();
        _channelTrackStage.Clear();
    }

    /// <summary>Серверный битрейт за окно - одна серия.</summary>
    public IReadOnlyList<ChartPoint> ServerBitrate() => _serverBitrate.ToPoints("bitrate");

    /// <summary>Число подписчиков за окно - одна серия.</summary>
    public IReadOnlyList<ChartPoint> ServerSubscribers() => _serverSubscribers.ToPoints("subscribers");

    /// <summary>
    /// Битрейт трека за окно (Mbps), мульти-серия по стадиям (source/decode/encode/channel).
    /// Пустой список, если по каналу/треку ещё нет истории.
    /// </summary>
    public IReadOnlyList<ChartPoint> TrackStageBitrate(string channelPath, int trackIndex) =>
        TrackStage(channelPath, trackIndex, static s => s.Bitrate);

    /// <summary>
    /// Латентность трека за окно (мс), мульти-серия по стадиям. Показывает, сколько тратит каждая
    /// стадия конвейера (чтение/декод/энкод/раздача) - приоритетная метрика диагностики.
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
            result.AddRange(pick(series).ToPoints(StageName(stage)));
        return result;
    }

    // Имя серии стадии = ключ, по которому UI (Charts/ChartPalettes.cs) подбирает цвет.
    private static string StageName(MetricsStage stage) => stage.ToString().ToLowerInvariant();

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
        private long _lastTs = long.MinValue;

        public RingSeries(int capacity)
        {
            _capacity = capacity;
            _points = new Queue<(long, double)>(capacity);
        }

        public void Add(long ts, double value)
        {
            if (ts <= _lastTs)
                return;
            _lastTs = ts;

            if (_points.Count >= _capacity)
                _points.Dequeue();
            _points.Enqueue((ts, value));
        }

        public void Clear()
        {
            _points.Clear();
            _lastTs = long.MinValue;
        }

        public IReadOnlyList<ChartPoint> ToPoints(string series)
        {
            var list = new List<ChartPoint>(_points.Count);
            foreach (var (ts, value) in _points)
                list.Add(new ChartPoint
                {
                    Ts = ts,
                    Value = value,
                    Series = series
                });
            return list;
        }
    }
}
