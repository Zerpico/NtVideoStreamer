using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Успешно закодирован один кадр в выходной пакет. Несёт размер результата и длительность
/// кодирования; средние, битрейт выхода и «кадров в секунду» считает агрегатор.
/// </summary>
public readonly struct EncodeMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }

    /// <summary>Длительность кодирования кадра в тиках Stopwatch.</summary>
    public required long DurationTicks { get; init; }
}

/// <summary>
/// Кадр пропущен энкодером (ошибка/отбрасывание, без выходного пакета). Отдельное событие;
/// агрегатор копит счётчик пропусков по треку.
/// </summary>
public readonly struct EncodeSkippedMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
}
