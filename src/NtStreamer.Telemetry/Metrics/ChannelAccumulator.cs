using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Telemetry;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Configuration;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Накопитель метрик одного канала: ячейки по стадиям <c>(трек, стадия)</c>, метаданные треков,
/// текущие подписчики и счётчик переподключений источника. Живёт только внутри цикла агрегатора
/// (single reader), поэтому без блокировок. <see cref="LastSeenUtc"/> используется для TTL-очистки.
/// </summary>
internal sealed class ChannelAccumulator
{
    private readonly string _channel;
    private readonly TelemetryConfig _config;
    private readonly Dictionary<int, ChannelTrackInfo> _trackMeta = new();
    private readonly Dictionary<(int track, MetricsStage stage), StageAccumulator> _stages = new();
    private readonly Dictionary<string, ISubscriberIdentity> _subscribers = new(StringComparer.Ordinal);
    private long _reconnects;

    public ChannelAccumulator(string channel, TelemetryConfig config)
    {
        _channel = channel;
        _config = config;
    }

    /// <summary>Момент последнего события по каналу — база для TTL-выселения молчащих каналов.</summary>
    public DateTime LastSeenUtc { get; private set; } = DateTime.UtcNow;

    public void Touch() => LastSeenUtc = DateTime.UtcNow;

    /// <summary>Обновить метаданные треков (кодек/геометрия) из разового объявления канала.</summary>
    public void DeclareTracks(in ChannelTracksMetric t)
    {
        foreach (var info in t.Tracks)
            _trackMeta[info.TrackIndex] = info;
    }

    /// <summary>Получить (или создать) ячейку накопителя для указанного трека и стадии.</summary>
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

    /// <summary>
    /// Выселить «мёртвые» стадии — те, по которым не было событий дольше TTL. Нужно, когда набор
    /// стадий трека меняется на лету (напр. выключили транскодирование → decode/encode замолкают):
    /// иначе они висели бы в снимке с замороженными значениями. Возвращает true, если что-то удалили.
    /// </summary>
    public bool EvictStaleStages(DateTime cutoff)
    {
        List<(int, MetricsStage)>? dead = null;
        foreach (var (key, acc) in _stages)
        {
            if (acc.LastActivityUtc < cutoff)
                (dead ??= new()).Add(key);
        }
        if (dead == null)
            return false;

        foreach (var key in dead)
            _stages.Remove(key);
        return true;
    }

    /// <summary>Учесть вход/выход подписчика (по факту событий от канала).</summary>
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

    /// <summary>Снять иммутабельный снимок канала: стадии, метаданные треков, подписчики, reconnects.</summary>
    public IChannelMetricsSnapshot Snapshot()
    {
        // Полный многостадийный вид: по одной записи на (трек, стадия).
        var stages = new StageTrackMetrics[_stages.Count];
        int si = 0;
        foreach (var acc in _stages.Values)
            stages[si++] = acc.ToMetrics();

        // Метаданные треков (кодек/геометрия).
        var infos = new List<TrackInfoSnapshot>(_trackMeta.Count);
        foreach (var (track, meta) in _trackMeta)
            infos.Add(new TrackInfoSnapshot
            {
                TrackIndex = track,
                MediaType = meta.MediaType,
                Codec = meta.CodecType,
                Width = meta.Width,
                Height = meta.Height,
                FrameRate = meta.FrameRate,
                SampleRate = meta.SampleRate,
                Channels = meta.Channels
            });

        var subs = SnapshotSubscribers();

        return new ChannelMetricsSnapshot(_channel, stages, infos, _reconnects, subs);
    }

    /// <summary>
    /// Зафиксировать подписчиков в иммутабельный вид: раскрыть группы-мьюксеры в конечных
    /// участников и прочитать <c>DroppedPackets</c> здесь, в цикле агрегатора — чтобы снимок был
    /// полностью самодостаточным и не держал живых ссылок.
    /// </summary>
    private IReadOnlyList<SubscriberSnapshot> SnapshotSubscribers()
    {
        if (_subscribers.Count == 0)
            return Array.Empty<SubscriberSnapshot>();

        var result = new List<SubscriberSnapshot>(_subscribers.Count);
        foreach (var subscriber in _subscribers.Values)
            foreach (var member in Expand(subscriber))
                result.Add(new SubscriberSnapshot
                {
                    SubscriberId = member.SubscriberId,
                    ConnectionId = member.ConnectionId,
                    DroppedPackets = member.DroppedPackets
                });
        return result;
    }

    /// <summary>
    /// Подписчик-группа (общий мьюксер) в метриках заменяется своими конечными клиентами:
    /// для канала он один получатель пакетов, а для отчёта — N зрителей.
    /// </summary>
    private static IEnumerable<ISubscriberIdentity> Expand(ISubscriberIdentity subscriber) =>
        subscriber is ISubscriberGroup group ? group.GetMembers() : [subscriber];
}
