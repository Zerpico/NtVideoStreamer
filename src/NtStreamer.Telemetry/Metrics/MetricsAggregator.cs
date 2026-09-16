using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Channels;
using NtStreamer.Telemetry.Configuration;
using NtStreamer.Telemetry.Diagnostics;
using System.Diagnostics;
using System.Threading.Channels;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Фоновый агрегатор push-метрик. Единственный читатель очереди событий: раскладывает их по
/// ячейкам <c>(канал, трек, стадия)</c>, копит счётчики, длительности и битрейт, а затем раз
/// в период публикует иммутабельный снимок. Вся «тяжесть» телеметрии (накопление, усреднение,
/// битрейт, «в секунду») заперта здесь и вне горячего пути; репортёры лишь эмитят факты.
/// </summary>
public sealed class MetricsAggregator : BackgroundService, IStreamMetricsCatalog
{
    private readonly MetricsSink _sink;
    private readonly TelemetryConfig _config;
    private readonly ILogger<MetricsAggregator> _logger;

    // Изменяемое состояние — трогает только цикл агрегатора (single reader), локи не нужны.
    private readonly Dictionary<string, ChannelAccumulator> _channels =
        new(StringComparer.OrdinalIgnoreCase);

    // Публикуемый снимок — читается потребителями без блокировок.
    private volatile IReadOnlyDictionary<string, IChannelMetricsSnapshot> _snapshot =
        new Dictionary<string, IChannelMetricsSnapshot>(StringComparer.OrdinalIgnoreCase);

    public MetricsAggregator(MetricsSink sink, IOptions<TelemetryConfig> config, ILogger<MetricsAggregator> logger)
    {
        _sink = sink;
        _config = config.Value;
        _logger = logger;
    }

    // ── IStreamMetricsCatalog (чтение снимка) ─────────────────────

    public IEnumerable<IChannelMetricsSnapshot> GetChannels() => _snapshot.Values;

    public IChannelMetricsSnapshot? TryGetChannel(string channel) =>
        _snapshot.TryGetValue(channel, out var snap) ? snap : null;

    // ── Фоновый цикл ──────────────────────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Max(100, _config.SnapshotIntervalMs));
        var reader = _sink.Reader;

        _logger.LogInformation("MetricsAggregator started (snapshot every {Interval} ms)", interval.TotalMilliseconds);

        try
        {
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                DrainQueue(reader);
                EvictStale();
                PublishSnapshot();
            }
        }
        catch (OperationCanceledException) { /* нормальная остановка */ }

        _logger.LogInformation("MetricsAggregator stopped");
    }

    private void DrainQueue(ChannelReader<IMetricEvent> reader)
    {
        while (reader.TryRead(out var evt))
            Apply(evt);
    }

    private void Apply(IMetricEvent evt)
    {
        switch (evt)
        {
            // ── Метаданные и жизненный цикл канала ────────────────
            case ChannelTracksMetric t:
                GetOrAdd(t.Channel).DeclareTracks(t);
                break;
            case ChannelClosedMetric c:
                _channels.Remove(c.Channel);
                break;
            case SubscriberMetric s:
                GetOrAdd(s.Channel).RecordSubscriber(s);
                break;

            // ── Стадия Channel (публикация подписчикам) ───────────
            case ChannelPacketMetric p:
                GetOrAdd(p.Channel).Stage(p.TrackIndex, MetricsStage.Channel)
                    .Throughput(p.Bytes, _config);
                break;

            // ── Стадия Source (чтение с файла / passthrough) ──────
            case SourceReadMetric r:
                GetOrAdd(r.Channel).Stage(r.TrackIndex, MetricsStage.Source)
                    .ThroughputWithLatency(r.Bytes, r.ReadDurationTicks, _config);
                break;

            // ── Стадия Decode ─────────────────────────────────────
            case DecodeMetric d:
                GetOrAdd(d.Channel).Stage(d.TrackIndex, MetricsStage.Decode)
                    .Latency(d.DurationTicks);
                break;
            case DecodeFailedMetric df:
                GetOrAdd(df.Channel).Stage(df.TrackIndex, MetricsStage.Decode)
                    .Error(1);
                break;

            // ── Стадия Encode ─────────────────────────────────────
            case EncodeMetric e:
                GetOrAdd(e.Channel).Stage(e.TrackIndex, MetricsStage.Encode)
                    .ThroughputWithLatency(e.Bytes, e.DurationTicks, _config);
                break;
            case EncodeSkippedMetric es:
                GetOrAdd(es.Channel).Stage(es.TrackIndex, MetricsStage.Encode)
                    .Error(1);
                break;

            // ── Реалтайм-источник (заготовки) ─────────────────────
            case SourceReceiveMetric rc:
                GetOrAdd(rc.Channel).Stage(rc.TrackIndex, MetricsStage.Source)
                    .ThroughputWithLatency(rc.Bytes, rc.ReceiveDurationTicks, _config);
                break;
            case SourceDropMetric drop:
                GetOrAdd(drop.Channel).Stage(drop.TrackIndex, MetricsStage.Source)
                    .Error(drop.Count);
                break;
            case SourceLinkMetric link:
                if (link.Kind == SourceLinkChange.Reconnected)
                    GetOrAdd(link.Channel).AddReconnect();
                break;

            default:
                break;
        }
    }

    private ChannelAccumulator GetOrAdd(string channel)
    {
        if (!_channels.TryGetValue(channel, out var acc))
        {
            acc = new ChannelAccumulator(channel, _config);
            _channels[channel] = acc;
        }
        acc.Touch();
        return acc;
    }

    private void EvictStale()
    {
        var ttl = _config.CellTtlSeconds;
        if (ttl <= 0)
            return;

        var cutoff = DateTime.UtcNow - TimeSpan.FromSeconds(ttl);
        List<string>? dead = null;
        foreach (var (channel, acc) in _channels)
        {
            if (acc.LastSeenUtc < cutoff)
                (dead ??= new List<string>()).Add(channel);
        }
        if (dead != null)
            foreach (var channel in dead)
                _channels.Remove(channel);
    }

    private void PublishSnapshot()
    {
        var snapshot = new Dictionary<string, IChannelMetricsSnapshot>(_channels.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (channel, acc) in _channels)
            snapshot[channel] = acc.Snapshot();
        _snapshot = snapshot;
    }

    // ── Аккумуляторы ──────────────────────────────────────────────

    private sealed class ChannelAccumulator
    {
        private readonly string _channel;
        private readonly TelemetryConfig _config;
        private readonly Dictionary<int, TrackMeta> _trackMeta = new();
        private readonly Dictionary<(int track, MetricsStage stage), StageAccumulator> _stages = new();
        private readonly Dictionary<string, ISubscriberIdentity> _subscribers = new(StringComparer.Ordinal);
        private long _reconnects;

        public ChannelAccumulator(string channel, TelemetryConfig config)
        {
            _channel = channel;
            _config = config;
        }

        public DateTime LastSeenUtc { get; private set; } = DateTime.UtcNow;
        public void Touch() => LastSeenUtc = DateTime.UtcNow;

        public void DeclareTracks(in ChannelTracksMetric t)
        {
            foreach (var info in t.Tracks)
                _trackMeta[info.TrackIndex] = new TrackMeta(
                    info.MediaType, info.CodecType,
                    info.Width, info.Height, info.FrameRate,
                    info.SampleRate, info.Channels);
        }

        public StageAccumulator Stage(int trackIndex, MetricsStage stage)
        {
            var key = (trackIndex, stage);
            if (!_stages.TryGetValue(key, out var acc))
            {
                acc = new StageAccumulator(trackIndex, stage, _config);
                _stages[key] = acc;
            }
            return acc;
        }

        public void AddReconnect() => _reconnects++;

        public void RecordSubscriber(in SubscriberMetric s)
        {
            switch (s.Change)
            {
                case SubscriberChange.Joined when s.Subscriber != null:
                    _subscribers[s.Subscriber.SubscriberId] = s.Subscriber;
                    break;
                case SubscriberChange.Left when s.SubscriberId != null:
                    _subscribers.Remove(s.SubscriberId);
                    break;
            }
        }

        public IChannelMetricsSnapshot Snapshot()
        {
            // Полный многостадийный вид.
            var stages = new StageTrackMetrics[_stages.Count];
            int si = 0;
            foreach (var acc in _stages.Values)
                stages[si++] = acc.ToMetrics();

            // Плоский вид (стадия Channel) — совместимость с текущим REST API.
            var flat = new List<TrackMetrics>();
            foreach (var ((track, stage), acc) in _stages)
            {
                if (stage != MetricsStage.Channel)
                    continue;
                _trackMeta.TryGetValue(track, out var meta);
                flat.Add(new TrackMetrics
                {
                    TrackIndex = track,
                    Codec = meta.Codec,
                    MediaType = meta.MediaType,
                    Bitrate = acc.Bitrate,
                    TotalBytes = acc.TotalBytes,
                    TotalPackets = acc.TotalItems
                });
            }

            // Метаданные треков (кодек/геометрия) для info-метрики.
            var infos = new List<TrackInfoSnapshot>(_trackMeta.Count);
            foreach (var (track, meta) in _trackMeta)
                infos.Add(new TrackInfoSnapshot
                {
                    TrackIndex = track,
                    MediaType = meta.MediaType,
                    Codec = meta.Codec,
                    Width = meta.Width,
                    Height = meta.Height,
                    FrameRate = meta.FrameRate,
                    SampleRate = meta.SampleRate,
                    Channels = meta.Channels
                });

            var subs = _subscribers.Count == 0
                ? Array.Empty<ISubscriberIdentity>()
                : _subscribers.Values.ToArray();

            return new ChannelMetricsSnapshot(_channel, flat, stages, infos, _reconnects, subs);
        }

        private readonly record struct TrackMeta(
            MediaType MediaType, CodecType Codec,
            int Width, int Height, double FrameRate,
            int SampleRate, int Channels);
    }

    /// <summary>Накопитель одной ячейки (трек, стадия): throughput + latency + ошибки.</summary>
    private sealed class StageAccumulator
    {
        private static readonly double StopwatchTicksPerSecond = Stopwatch.Frequency;

        private readonly int _trackIndex;
        private readonly MetricsStage _stage;
        private readonly BitrateCalculator _bitrate;

        private long _items;
        private long _bytes;
        private long _errors;

        private long _latencyCount;
        private long _latencySumTicks;
        private long _latencyMinTicks = long.MaxValue;
        private long _latencyMaxTicks;

        public StageAccumulator(int trackIndex, MetricsStage stage, TelemetryConfig config)
        {
            _trackIndex = trackIndex;
            _stage = stage;
            // Битрейт считается в шкале Stopwatch, т.к. timestamp'ы событий — тики Stopwatch.
            _bitrate = new BitrateCalculator(
                config.BitrateWindowSeconds, config.BitrateMinSamples, config.BitrateEwmaAlpha,
                ticksPerSecond: StopwatchTicksPerSecond);
        }

        public long TotalItems => _items;
        public long TotalBytes => _bytes;
        public double Bitrate => _bitrate.GetBitrate();

        public void Throughput(int bytes, TelemetryConfig config)
        {
            _items++;
            _bytes += bytes;
            if (config.Enabled)
                _bitrate.RecordPacket(Stopwatch.GetTimestamp(), bytes);
        }

        public void ThroughputWithLatency(int bytes, long durationTicks, TelemetryConfig config)
        {
            Throughput(bytes, config);
            AddLatency(durationTicks);
        }

        public void Latency(long durationTicks)
        {
            _items++;
            AddLatency(durationTicks);
        }

        public void Error(int count) => _errors += count;

        private void AddLatency(long durationTicks)
        {
            if (durationTicks < 0)
                durationTicks = 0;
            _latencyCount++;
            _latencySumTicks += durationTicks;
            if (durationTicks < _latencyMinTicks) _latencyMinTicks = durationTicks;
            if (durationTicks > _latencyMaxTicks) _latencyMaxTicks = durationTicks;
        }

        public StageTrackMetrics ToMetrics()
        {
            TimeSpan avg = TimeSpan.Zero, min = TimeSpan.Zero, max = TimeSpan.Zero;
            if (_latencyCount > 0)
            {
                avg = FromStopwatchTicks(_latencySumTicks / (double)_latencyCount);
                min = FromStopwatchTicks(_latencyMinTicks);
                max = FromStopwatchTicks(_latencyMaxTicks);
            }

            return new StageTrackMetrics
            {
                TrackIndex = _trackIndex,
                Stage = _stage,
                TotalItems = _items,
                TotalBytes = _bytes,
                Bitrate = _bitrate.GetBitrate(),
                AvgDuration = avg,
                MinDuration = min,
                MaxDuration = max,
                Errors = _errors
            };
        }

        private static TimeSpan FromStopwatchTicks(double ticks) =>
            TimeSpan.FromSeconds(ticks / StopwatchTicksPerSecond);
    }

    private sealed class ChannelMetricsSnapshot : IChannelMetricsSnapshot
    {
        public ChannelMetricsSnapshot(
            string channel,
            IReadOnlyList<TrackMetrics> tracks,
            IReadOnlyList<StageTrackMetrics> stages,
            IReadOnlyList<TrackInfoSnapshot> trackInfos,
            long sourceReconnects,
            IReadOnlyList<ISubscriberIdentity> subscribers)
        {
            Channel = channel;
            Tracks = tracks;
            Stages = stages;
            TrackInfos = trackInfos;
            SourceReconnects = sourceReconnects;
            Subscribers = subscribers;
        }

        public string Channel { get; }
        public IReadOnlyList<TrackMetrics> Tracks { get; }
        public IReadOnlyList<StageTrackMetrics> Stages { get; }
        public IReadOnlyList<TrackInfoSnapshot> TrackInfos { get; }
        public long SourceReconnects { get; }
        public IReadOnlyList<ISubscriberIdentity> Subscribers { get; }
    }
}
