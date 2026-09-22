using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Факт доставки пакета подписчикам канала. Самое частое событие телеметрии —
/// эмитится в горячем пути публикации, поэтому это value-тип без собственного состояния.
/// </summary>
public readonly struct ChannelPacketMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }
    public required bool IsKeyPacket { get; init; }

    /// <summary>
    /// Длительность fan-out'а пакета подписчикам в тиках Stopwatch (время раздачи в очереди
    /// подписчиков). 0, если у канала нет подписчиков или замер не выполнялся.
    /// </summary>
    public long FanoutDurationTicks { get; init; }
}
