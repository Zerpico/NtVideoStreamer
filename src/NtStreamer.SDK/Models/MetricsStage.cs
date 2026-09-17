namespace NtStreamer.SDK.Models;

/// <summary>
/// Стадия конвейера обработки, к которой относятся метрики трека (клиентский контракт).
/// Зеркалит серверный <c>NtStreamer.Core.Abstractions.Telemetry.MetricsStage</c>; неизвестные
/// будущие стадии сервер маппит в <see cref="Unknown"/>, чтобы старый клиент не ломался.
/// На проводе — snake_case-строкой.
/// </summary>
public enum MetricsStage
{
    Unknown = 0,
    Source,
    Decode,
    Encode,
    Channel,
}
