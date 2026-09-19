using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Успешно декодирован один кадр. Несёт длительность декода; среднее/минимум/максимум и
/// «кадров в секунду» считает агрегатор из потока этих событий.
/// </summary>
public readonly struct DecodeMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }

    /// <summary>Длительность декодирования кадра в тиках Stopwatch.</summary>
    public required long DurationTicks { get; init; }
}

/// <summary>
/// Ошибка декодирования (кадр не получен). Отдельное событие, а не флаг: при ошибке
/// длительность бессмысленна. Агрегатор копит счётчик ошибок и процент по треку.
/// </summary>
public readonly struct DecodeFailedMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
}
