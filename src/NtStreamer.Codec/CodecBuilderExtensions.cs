
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Codec.Demuxer;
using NtStreamer.Codec.Encoder;
using NtStreamer.Codec.Muxer;
using NtStreamer.Core.Abstractions.Codecs;

namespace NtStreamer.Codec;

public static class CodecBuilderExtensions
{
    public static IHostApplicationBuilder UseCodecServices(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<IFmp4MuxerEngineFactory, Fmp4MuxerEngineFactory>();
        builder.Services.TryAddSingleton<IWebMMuxerEngineFactory, WebMMuxerEngineFactory>();
        builder.Services.AddSingleton<IEncoderBuilder, EncoderBuilder>();
        builder.Services.AddSingleton<IFileDemuxerFactory, FileDemuxerFactory>();
        builder.Services.AddSingleton<IMediaFileBuilder, DemuxerMediaInfoBuilder>();
        return builder;
    }
}
