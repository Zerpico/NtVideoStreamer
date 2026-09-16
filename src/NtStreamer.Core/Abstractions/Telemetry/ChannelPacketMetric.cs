namespace NtStreamer.Core.Abstractions.Telemetry;

/// <summary>
/// Факт доставки пакета подписчикам канала. Самое частое событие телеметрии —
/// эмитится в горячем пути публикации, поэтому это value-тип без собственного состояния.
/// </summary>
public readonly struct ChannelPacketMetric : IMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }
    public required bool IsKeyPacket { get; init; }
}
