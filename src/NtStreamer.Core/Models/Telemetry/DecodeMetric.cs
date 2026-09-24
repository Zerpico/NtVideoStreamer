using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Успешно декодирован один кадр. Средние считает агрегатор
/// </summary>
public readonly struct DecodeMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }

    /// <summary>Д Длительность декодирования кадра в тиках Stopwatch </summary>
    public required long DurationTicks { get; init; }
}

/// <summary>
/// Ошибка декодирования: кадр не получен
/// </summary>
public readonly struct DecodeFailedMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
}
