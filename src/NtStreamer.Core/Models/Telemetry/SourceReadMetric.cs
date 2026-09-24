using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Источник прочитал один пакет (File read, passthrough)
/// Счётчики и битрейт выводит агрегатор
/// </summary>
public readonly struct SourceReadMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }

    /// <summary> Длительность чтения в тиках Stopwatch </summary>
    public required long ReadDurationTicks { get; init; }
}
