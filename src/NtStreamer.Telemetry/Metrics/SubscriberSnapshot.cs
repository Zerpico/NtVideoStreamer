namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Иммутабельный снимок идентичности подписчика на момент публикации агрегатором. 
/// В отличие от live <c>ISubscriberIdentity</c>, значения (в т.ч. <see cref="DroppedPackets"/>) фиксируются в агрегаторе
/// </summary>
public sealed class SubscriberSnapshot
{
    public required string SubscriberId { get; init; }
    public required string ConnectionId { get; init; }
    public long DroppedPackets { get; init; }
}
