
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Codec.Demuxer;
using NtStreamer.Codec.Encoder;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Codec.Muxer.Webm;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;

namespace NtStreamer.Codec;

public static class CodecBuilderExtensions
{
    public static IHostApplicationBuilder UseCodecServices(this IHostApplicationBuilder builder)
    {
        // Муксеры - это провайдеры доставки (IMseMuxerFactory : IStreamDeliveryProvider),
        // поэтому достаточно одной регистрации на каждый: каталог сам отберёт из общего
        // списка те, что умеют муксить. TryAddEnumerable защищает от дублей, если
        // UseCodecServices() вызовут повторно.
        builder.Services.TryAddEnumerable(new[]
        {
            ServiceDescriptor.Singleton<IStreamDeliveryProvider, Fmp4MuxerFactory>(),
            ServiceDescriptor.Singleton<IStreamDeliveryProvider, WebmMuxerFactory>(),
        });
        builder.Services.AddSingleton<IEncoderBuilder, EncoderBuilder>();
        builder.Services.AddSingleton<IFileDemuxerFactory, FileDemuxerFactory>();
        builder.Services.AddSingleton<IMediaFileBuilder, DemuxerMediaInfoBuilder>();
        return builder;
    }
}
