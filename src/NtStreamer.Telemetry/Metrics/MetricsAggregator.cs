using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Telemetry;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Configuration;
using System.Threading.Channels;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Фоновый агрегатор push-метрик. Единственный читатель очереди событий: раскладывает их по
/// ячейкам <c>(канал, трек, стадия)</c>, копит счётчики, длительности и битрейт, а затем раз
/// в период публикует иммутабельный снимок. Вся «тяжесть» телеметрии (накопление, усреднение,
/// битрейт, «в секунду») заперта здесь и вне горячего пути; репортёры лишь эмитят факты.
/// </summary>
internal sealed class MetricsAggregator : BackgroundService, IStreamMetricsCatalog
{
    private readonly MetricsSink _sink;
    private readonly TelemetryConfig _config;
    private readonly ILogger<MetricsAggregator> _logger;

    // Изменяемое состояние — трогает только цикл агрегатора (single reader), локи не нужны.
    private readonly Dictionary<string, ChannelAccumulator> _channels =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ConnectionAccumulator> _connections =
        new(StringComparer.Ordinal);

    // Публикуемые снимки — читаются потребителями без блокировок.
    private volatile IReadOnlyDictionary<string, IChannelMetricsSnapshot> _snapshot =
        new Dictionary<string, IChannelMetricsSnapshot>(StringComparer.OrdinalIgnoreCase);
    private volatile IReadOnlyDictionary<string, IConnectionMetricsSnapshot> _connectionSnapshot =
        new Dictionary<string, IConnectionMetricsSnapshot>(StringComparer.Ordinal);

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

    public IEnumerable<IConnectionMetricsSnapshot> GetConnections() => _connectionSnapshot.Values;

    public IConnectionMetricsSnapshot? TryGetConnection(string connectionId) =>
        _connectionSnapshot.TryGetValue(connectionId, out var snap) ? snap : null;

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
            {
                var cell = GetOrAdd(p.Channel).Stage(p.TrackIndex, MetricsStage.Channel);
                cell.Throughput(p.Bytes, _config);
                // Латентность fan-out учитываем только когда были подписчики (иначе 0 —
                // раздавать некому, и это не «мгновенная операция», а отсутствие меры).
                if (p.FanoutDurationTicks > 0)
                    cell.AddLatencyOnly(p.FanoutDurationTicks);
            }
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

            // ── Соединения подписчиков (RTSP/MSE) ─────────────────
            case ConnectionOpenedMetric co:
                _connections[co.ConnectionId] =
                    new ConnectionAccumulator(co.ConnectionId, co.Protocol, co.RemoteEndPoint);
                break;
            case ConnectionSendMetric cs2:
                if (_connections.TryGetValue(cs2.ConnectionId, out var sendAcc))
                {
                    sendAcc.RecordSend(cs2.Bytes);
                    sendAcc.Touch();
                }
                break;
            case ConnectionReceiveMetric cr:
                if (_connections.TryGetValue(cr.ConnectionId, out var recvAcc))
                {
                    recvAcc.RecordReceive(cr.Bytes);
                    recvAcc.Touch();
                }
                break;
            case ConnectionClosedMetric cc:
                _connections.Remove(cc.ConnectionId);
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

        List<string>? deadChannels = null;
        foreach (var (channel, acc) in _channels)
        {
            if (acc.LastSeenUtc < cutoff)
                (deadChannels ??= new List<string>()).Add(channel);
        }
        if (deadChannels != null)
            foreach (var channel in deadChannels)
                _channels.Remove(channel);

        List<string>? deadConns = null;
        foreach (var (id, acc) in _connections)
        {
            if (acc.LastSeenUtc < cutoff)
                (deadConns ??= new List<string>()).Add(id);
        }
        if (deadConns != null)
            foreach (var id in deadConns)
                _connections.Remove(id);
    }

    private void PublishSnapshot()
    {
        var snapshot = new Dictionary<string, IChannelMetricsSnapshot>(_channels.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (channel, acc) in _channels)
            snapshot[channel] = acc.Snapshot();
        _snapshot = snapshot;

        var connSnapshot = new Dictionary<string, IConnectionMetricsSnapshot>(_connections.Count, StringComparer.Ordinal);
        foreach (var (id, acc) in _connections)
            connSnapshot[id] = acc.Snapshot();
        _connectionSnapshot = connSnapshot;
    }
}
