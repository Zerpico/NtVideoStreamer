namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Иммутабельный снимок идентичности подписчика на момент публикации агрегатором. В отличие от
/// живого <c>ISubscriberIdentity</c>, значения (в т.ч. <see cref="DroppedPackets"/>) фиксируются
/// в цикле агрегатора — потребители (OTel/REST) читают готовые числа, а не живой объект.
/// Группы-мьюксеры при снятии снимка разворачиваются в конечных участников.
/// </summary>
public sealed class SubscriberSnapshot
{
    public required string SubscriberId { get; init; }
    public required string ConnectionId { get; init; }
    public long DroppedPackets { get; init; }
}
