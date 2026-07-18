using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Configuration;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.DI;

public static class StreamingCoreBuilderExtensions
{
    public static IHostApplicationBuilder UseStreamingCore(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<StreamingCore>();
        builder.Services.TryAddSingleton<IChannelRegistry>(sp => sp.GetRequiredService<StreamingCore>());
        builder.Services.TryAddSingleton<IProducerRegistry>(sp => sp.GetRequiredService<StreamingCore>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<StreamingCore>());

        builder.Services.TryAddSingleton<ISourceManager, SourceManager>();
        builder.Services.AddHostedService(sp => (SourceManager)sp.GetRequiredService<ISourceManager>());

        return builder;
    }
}
