using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Доставка пакета подписчикам канала (горячий путь, поэтому value-тип).
/// </summary>
public readonly struct ChannelPacketMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }
    public required bool IsKeyPacket { get; init; }

    // Время fan-out'а по подписчикам в тиках Stopwatch. 0, если подписчиков нет.
    public long FanoutDurationTicks { get; init; }
}
