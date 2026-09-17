using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;

namespace NtStreamer.Telemetry.Channels;

/// <summary>
/// Метрики одного трека канала: метаданные (кодек/геометрия) + разрез по стадиям конвейера.
/// Плоских «итоговых» чисел на уровне трека нет — они лежат в соответствующей стадии
/// (например publish-числа — в <see cref="MetricsStage.Channel"/>).
/// </summary>
public class TrackMetrics
{
    public int TrackIndex { get; set; }
    public MediaType MediaType { get; set; }
    public CodecType Codec { get; set; }

    // Метаданные (0, если неизвестно / неприменимо к типу трека).
    public int Width { get; set; }
    public int Height { get; set; }
    public double FrameRate { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }

    /// <summary>Метрики трека по стадиям (source/decode/encode/channel) — сырые числа.</summary>
    public IReadOnlyList<StageMetrics> Stages { get; set; } = Array.Empty<StageMetrics>();
}

/// <summary>
/// Посчитанные метрики трека на одной стадии конвейера. Заполнены только релевантные меры:
/// у чтения/публикации — throughput, у декода/энкода — латентность и ошибки.
/// </summary>
public class StageMetrics
{
    public MetricsStage Stage { get; set; }
    public long TotalItems { get; set; }
    public long TotalBytes { get; set; }
    public double Bitrate { get; set; }
    public TimeSpan AvgDuration { get; set; }
    public TimeSpan MinDuration { get; set; }
    public TimeSpan MaxDuration { get; set; }
    public long Errors { get; set; }
}
