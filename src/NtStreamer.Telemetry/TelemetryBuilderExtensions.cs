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
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SystemMetricsCollector>());

        // Push-телеметрия: приёмник событий (IMetricsSink) принимает факты от компонентов
        // и складывает в очередь; фоновый агрегатор (MetricsAggregator) дренит её, считает и
        // публикует снимок метрик (IStreamMetricsCatalog).
        builder.Services.TryAddSingleton<MetricsSink>();
        builder.Services.TryAddSingleton<IMetricsSink>(sp => sp.GetRequiredService<MetricsSink>());

        builder.Services.TryAddSingleton<MetricsAggregator>();
        builder.Services.TryAddSingleton<IStreamMetricsCatalog>(sp => sp.GetRequiredService<MetricsAggregator>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MetricsAggregator>());

        // Экспорт в OpenTelemetry (OTLP) и мост-инструменты поднимаются только если включены на старте.
        if (config.EnableOpenTelemetry)
        {
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(serviceName))
                .WithMetrics(metrics =>
                {
                    metrics.AddMeter("NtStreamer");
                    metrics.AddOtlpExporter();
                });

            builder.Services.AddHostedService<StreamingMetrics>();
        }

        return builder;
    }
}
