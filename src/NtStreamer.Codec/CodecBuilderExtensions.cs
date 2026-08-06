
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Codec.Muxer;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Codec;

public static class CodecBuilderExtensions
{
    public static IHostApplicationBuilder UseCodecServices(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<IFmp4MuxerEngineFactory, Fmp4MuxerEngineFactory>();
        return builder;
    }
}