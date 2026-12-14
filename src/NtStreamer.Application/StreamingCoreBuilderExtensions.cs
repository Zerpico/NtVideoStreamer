using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Delivery;
using NtStreamer.Application.Mse;
using NtStreamer.Application.Realtime;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Delivery;

namespace NtStreamer.Application;

public static class StreamingCoreBuilderExtensions
{
    public static IHostApplicationBuilder UseStreamingCore(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<IChannelChangeBus, ChannelChangeBus>();

        builder.Services.TryAddSingleton<ChannelRegistryService>();
        builder.Services.TryAddSingleton<ChannelStatusStore>();
        builder.Services.TryAddSingleton<IChannelRegistry>(sp => sp.GetRequiredService<ChannelRegistryService>());
        builder.Services.TryAddSingleton<IChannelRegistryInternal>(sp => sp.GetRequiredService<ChannelRegistryService>());

        builder.Services.TryAddSingleton<ProducerRegistryService>();
        builder.Services.TryAddSingleton<IProducerRegistry>(sp => sp.GetRequiredService<ProducerRegistryService>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ProducerRegistryService>());

        builder.Services.TryAddSingleton<MseMuxerRegistry>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IStreamDeliveryProvider, RtspDeliveryProvider>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IStreamDeliveryProvider, RtmpDeliveryProvider>());
        builder.Services.TryAddSingleton<IStreamDeliveryCatalog, StreamDeliveryCatalog>();

        builder.Services.TryAddSingleton<ISourceManager, SourceManager>();
        builder.Services.AddHostedService(sp => (SourceManager)sp.GetRequiredService<ISourceManager>());

        builder.Services.TryAddSingleton<IChannelService, ChannelService>();

        return builder;
    }
}
