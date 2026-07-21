using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application;

public static class StreamingCoreBuilderExtensions
{
    public static IHostApplicationBuilder UseStreamingCore(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<ChannelRegistryService>();
        builder.Services.TryAddSingleton<IChannelRegistry>(sp => sp.GetRequiredService<ChannelRegistryService>());

        builder.Services.TryAddSingleton<ProducerRegistryService>();
        builder.Services.TryAddSingleton<IProducerRegistry>(sp => sp.GetRequiredService<ProducerRegistryService>());

        builder.Services.TryAddSingleton<StreamingCore>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<StreamingCore>());

        builder.Services.TryAddSingleton<ISourceManager, SourceManager>();
        builder.Services.AddHostedService(sp => (SourceManager)sp.GetRequiredService<ISourceManager>());

        builder.Services.TryAddSingleton<IChannelService, ChannelService>();

        return builder;
    }
}
