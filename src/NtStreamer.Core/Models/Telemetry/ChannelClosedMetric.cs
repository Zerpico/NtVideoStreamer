using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Закрытие канала: агрегатор сразу чистит его ячейки, не ждя TTL (TTL - страховка на случай потери события)
/// </summary>
public readonly struct ChannelClosedMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
}
