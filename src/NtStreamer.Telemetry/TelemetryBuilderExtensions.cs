using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using NtStreamer.Telemetry.System;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NtStreamer.Telemetry.Metrics;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Configuration;

namespace NtStreamer.Telemetry;

public static class TelemetryBuilderExtensions
{
    public static IHostApplicationBuilder UseTelemetry(this IHostApplicationBuilder builder)
    {
        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? "NtStreamer";

        var telemetrySection = builder.Configuration.GetSection("Telemetry");
        builder.Services.Configure<TelemetryConfig>(telemetrySection);

        // Стартовый снимок конфига: OTLP-экспортёр и OTel-пайплайн регистрируются в DI один раз
        // при старте и не поднимаются/не гасятся в рантайме - это конфигурация хоста, а не рычаг.
        // "Мягко горячая" часть (EnableOpenTelemetry на лету) реализована в StreamingMetrics:
        // при выключении инструменты перестают отдавать measurement'ы, но экспортёр остаётся.
        var config = telemetrySection.Get<TelemetryConfig>() ?? new TelemetryConfig();

        builder.Services.AddSingleton<SystemMetricsCollector>();
        builder.Services.AddSingleton<ISystemMetricsCollector>(sp => sp.GetRequiredService<SystemMetricsCollector>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, SystemMetricsHostedService>());

        // Push-телеметрия: приёмник событий (IMetricsSink) принимает факты от компонентов
        // и складывает в очередь; фоновый агрегатор (MetricsAggregator) дренит её, считает и
        // публикует снимок метрик (IStreamMetricsCatalog).
        builder.Services.TryAddSingleton<MetricsSink>();
        builder.Services.TryAddSingleton<IMetricsSink>(sp => sp.GetRequiredService<MetricsSink>());

        builder.Services.TryAddSingleton<MetricsAggregator>();
        builder.Services.TryAddSingleton<IStreamMetricsCatalog>(sp => sp.GetRequiredService<MetricsAggregator>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, MetricsAggregatorHostedService>());

        // Экспорт в OpenTelemetry (OTLP) и мост-инструменты поднимаются только если включены на старте.
        if (config.EnableOpenTelemetry)
        {
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(serviceName))
                .WithMetrics(metrics =>
                {
                    metrics.AddMeter("NtStreamer");
                    metrics.AddMeter("NtStreamer.MediaDelivery");
                    metrics.AddOtlpExporter();
                });

            builder.Services.AddHostedService<StreamingMetrics>();
        }

        return builder;
    }
}

/// <summary>
/// Адаптер к <see cref="SystemMetricsCollector"/>: отдельный тип нужен, чтобы повторный
/// <c>UseTelemetry()</c> не зарегистрировал второй hosted service (и второй читатель канала).
/// </summary>
internal sealed class SystemMetricsHostedService(SystemMetricsCollector collector) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => collector.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => collector.StopAsync(cancellationToken);
}

/// <summary>Адаптер к <see cref="MetricsAggregator"/> по той же причине.</summary>
internal sealed class MetricsAggregatorHostedService(MetricsAggregator aggregator) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => aggregator.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => aggregator.StopAsync(cancellationToken);
}
