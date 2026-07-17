using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.DI;

public static class StreamingCoreBuilderExtensions
{
    public static IHostApplicationBuilder UseStreamingCore(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<StreamingCore>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<StreamingCore>());
        builder.Services.TryAddSingleton<IChannelRegistry>(sp => sp.GetRequiredService<StreamingCore>());
        return builder;
    }
}
