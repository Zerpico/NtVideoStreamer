using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Иммутабельный снимок метрик одного канала, публикуемый агрегатором раз в период.
/// Читается потребителями (OTel/REST) без блокировок — это готовый результат, а не живое
/// состояние накопителя.
/// </summary>
internal sealed class ChannelMetricsSnapshot : IChannelMetricsSnapshot
{
    public ChannelMetricsSnapshot(
        string channel,
        IReadOnlyList<StageTrackMetrics> stages,
        IReadOnlyList<TrackInfoSnapshot> trackInfos,
        long sourceReconnects,
        IReadOnlyList<ISubscriberIdentity> subscribers)
    {
        Channel = channel;
        Stages = stages;
        TrackInfos = trackInfos;
        SourceReconnects = sourceReconnects;
        Subscribers = subscribers;
    }

    public string Channel { get; }
    public IReadOnlyList<StageTrackMetrics> Stages { get; }
    public IReadOnlyList<TrackInfoSnapshot> TrackInfos { get; }
    public long SourceReconnects { get; }
    public IReadOnlyList<ISubscriberIdentity> Subscribers { get; }
}
