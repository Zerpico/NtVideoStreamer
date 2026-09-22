using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Сигнал закрытия канала: агрегатор по нему сразу вычищает все ячейки метрик этого потока,
/// не дожидаясь TTL. TTL остаётся подстраховкой на случай потери этого события (drop очереди).
/// </summary>
public readonly struct ChannelClosedMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
}
