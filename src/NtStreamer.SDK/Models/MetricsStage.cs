namespace NtStreamer.SDK.Models;

/// <summary>
/// Стадия конвейера, к которой относятся метрики трека. 
/// Зеркалит серверный <c>NtStreamer.Core.Abstractions.Telemetry.MetricsStage</c>
/// </summary>
public enum MetricsStage
{
    Unknown = 0,
    Source,
    Decode,
    Encode,
    Channel,
}
