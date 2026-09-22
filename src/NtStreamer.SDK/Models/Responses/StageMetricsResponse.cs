using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Сырые метрики трека на одной стадии конвейера. Заполнены только релевантные меры
/// (у throughput-стадий — items/bytes/bitrate, у latency-стадий — длительности и ошибки);
/// клиент агрегирует/отображает по своему усмотрению.
/// </summary>
public class StageMetricsResponse
{
    public MetricsStage Stage { get; set; }
    public long TotalItems { get; set; }
    public long TotalBytes { get; set; }

    /// <summary>Битрейт стадии, бит/с.</summary>
    public double Bitrate { get; set; }

    /// <summary>Средняя длительность операции (ISO 8601). TimeSpan.Zero, если стадия без латентности.</summary>
    public TimeSpan AvgDuration { get; set; }
    public TimeSpan MinDuration { get; set; }
    public TimeSpan MaxDuration { get; set; }

    /// <summary>Ошибки/пропуски/дропы стадии.</summary>
    public long Errors { get; set; }
}
