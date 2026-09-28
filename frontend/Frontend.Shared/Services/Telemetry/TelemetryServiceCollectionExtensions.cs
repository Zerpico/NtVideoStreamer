using Microsoft.Extensions.DependencyInjection;

namespace NtStreamer.Frontend.Shared.Services.Telemetry;

public static class TelemetryServiceCollectionExtensions
{
    /// <summary>
    /// Регистрирует реализацию телеметрии. Позже push-транспорт подменяется здесь одной
    /// строкой, потребители (<see cref="ITelemetryClient"/>) не меняются.
    /// </summary>
    public static IServiceCollection AddTelemetryClient(this IServiceCollection services)
        => services.AddSingleton<ITelemetryClient, PollingTelemetryClient>();
}
