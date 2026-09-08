using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Delivery;
using NtStreamer.Application.Mse;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Telemetry;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Configuration;
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Application;

public static class StreamingCoreBuilderExtensions
{
    public static IHostApplicationBuilder UseStreamingCore(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<ChannelRegistryService>();
        builder.Services.TryAddSingleton<IChannelRegistry>(sp => sp.GetRequiredService<ChannelRegistryService>());

        builder.Services.TryAddSingleton<ProducerRegistryService>();
        builder.Services.TryAddSingleton<IProducerRegistry>(sp => sp.GetRequiredService<ProducerRegistryService>());

        builder.Services.TryAddSingleton<ConnectionRegistry>();
        builder.Services.TryAddSingleton<IConnectionRegistry>(sp => sp.GetRequiredService<ConnectionRegistry>());
        builder.Services.TryAddSingleton<IChannelMetricsSource, ChannelMetricsSource>();
        builder.Services.TryAddSingleton<MseMuxerRegistry>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IStreamDeliveryProvider, RtspDeliveryProvider>());
        builder.Services.TryAddSingleton<IStreamDeliveryCatalog, StreamDeliveryCatalog>();

        builder.Services.TryAddSingleton<StreamingCore>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<StreamingCore>());

        builder.Services.TryAddSingleton<ISourceManager, SourceManager>();
        builder.Services.AddHostedService(sp => (SourceManager)sp.GetRequiredService<ISourceManager>());

        builder.Services.TryAddSingleton<IChannelService, ChannelService>();
        builder.Services.TryAddSingleton<IMetricsCollector, MetricsCollector>();
        builder.Services.AddHostedService<StreamingMetrics>();
        builder.Services.TryAddSingleton<IStreamingMetrics>(sp => sp.GetRequiredService<StreamingMetrics>());

        builder.Services.Configure<TelemetryConfig>(builder.Configuration.GetSection("Telemetry"));
        return builder;
    }
}
