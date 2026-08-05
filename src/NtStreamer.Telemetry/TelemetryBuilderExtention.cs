using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using NtStreamer.Telemetry.System;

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

        return builder;
    }
}
