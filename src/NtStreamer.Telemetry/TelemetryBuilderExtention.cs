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
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Telemetry;

public static class TelemetryBuilderExtensions
{
    public static IHostApplicationBuilder UseTelemetry(this IHostApplicationBuilder builder)
    {
        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? "NtStreamer";
        var exporter = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithMetrics(metrics =>
            {
                metrics.AddMeter("NtStreamer");
                metrics.AddOtlpExporter();
            });

        builder.Services.AddSingleton<SystemMetricsCollector>();
        builder.Services.AddSingleton<ISystemMetricsCollector>(sp => sp.GetRequiredService<SystemMetricsCollector>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SystemMetricsCollector>());

        builder.Services.TryAddSingleton<IConnectionRegistry, ConnectionRegistry>();

        // Push-телеметрия: приёмник событий (IMetricsSink) принимает факты от компонентов
        // и складывает в очередь; фоновый агрегатор (MetricsAggregator) дренит её, считает и
        // публикует снимок метрик (IStreamMetricsCatalog).
        builder.Services.TryAddSingleton<MetricsSink>();
        builder.Services.TryAddSingleton<IMetricsSink>(sp => sp.GetRequiredService<MetricsSink>());

        builder.Services.TryAddSingleton<MetricsAggregator>();
        builder.Services.TryAddSingleton<IStreamMetricsCatalog>(sp => sp.GetRequiredService<MetricsAggregator>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MetricsAggregator>());

        builder.Services.TryAddSingleton<IMetricsCollector, MetricsCollector>();
        builder.Services.AddHostedService<StreamingMetrics>();

        builder.Services.Configure<TelemetryConfig>(builder.Configuration.GetSection("Telemetry"));

        return builder;
    }
}
