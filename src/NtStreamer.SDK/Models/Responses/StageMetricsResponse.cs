using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Сырые метрики трека на одной стадии конвейера; заполнены только релевантные меры
/// (items/bytes/bitrate у throughput-стадий, длительности и ошибки у latency-стадий)
/// </summary>
public class StageMetricsResponse
{
    public MetricsStage Stage { get; set; }
    public long TotalItems { get; set; }
    public long TotalBytes { get; set; }

    // Бит/с.
    public double Bitrate { get; set; }

    // Средняя длительность (ISO 8601); Zero, если стадия без латентности.
    public TimeSpan AvgDuration { get; set; }
    public TimeSpan MinDuration { get; set; }
    public TimeSpan MaxDuration { get; set; }

    // Ошибки/пропуски/дропы стадии.
    public long Errors { get; set; }
}
