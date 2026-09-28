using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Services.Telemetry;

/// <summary>
/// Единая точка доступа к телеметрии. Компоненты зависят только от этого контракта и не
/// знают, откуда данные: сейчас это polling поверх REST, позже может быть SignalR-push.
/// Наружу отдаются существующие SDK-модели метрик, чтобы смена транспорта не трогала UI.
/// </summary>
public interface ITelemetryClient
{
    ITelemetrySubscription<ServerMetricsResponse> Server { get; }

    ITelemetrySubscription<SystemMetricsResponse> System { get; }

    /// <summary>Метрики всех каналов - источник данных для списка каналов</summary>
    ITelemetrySubscription<IReadOnlyList<ChannelMetricsResponse>> Channels { get; }

    /// <summary>Метрики одного канала</summary>
    ITelemetrySubscription<ChannelMetricsResponse> Channel(string path);
}
