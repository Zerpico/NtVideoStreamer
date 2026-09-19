using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Источник прочитал один пакет (File read, passthrough). Репортёр сообщает только факт:
/// размер и сколько заняло чтение. Счётчики, битрейт и «пакетов в секунду» выводит агрегатор.
/// </summary>
public readonly struct SourceReadMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }

    /// <summary>Длительность операции чтения в тиках Stopwatch (дельта двух GetTimestamp).</summary>
    public required long ReadDurationTicks { get; init; }
}
