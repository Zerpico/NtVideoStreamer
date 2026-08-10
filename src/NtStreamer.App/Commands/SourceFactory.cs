using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Configuration;
using NtStreamer.Sources.File;
using NtStreamer.Sources.Generator;

namespace NtStreamer.App.Commands;

public sealed class SourceFactory : ISourceFactory
{
    private readonly IServiceProvider _services;

    public SourceFactory(IServiceProvider services)
    {
        _services = services;
    }

    public IMediaProducer Create(SourceConfig config) => config switch
    {
        FileSourceConfig fsc => CreateFileSource(fsc),
        GeneratorSourceConfig gsc => CreateGenerator(gsc),
        _ => throw new ArgumentException($"Unknown source config type: {config.GetType().Name}")
    };

    private IMediaProducer CreateFileSource(FileSourceConfig config)
    {
        var logger = _services.GetRequiredService<ILogger<FileSource>>();
        var demuxer = _services.GetRequiredService<IFileDemuxerFactory>().Create(config.FilePath);
        return new FileSource(config.Path, demuxer, logger);
    }

    private IMediaProducer CreateGenerator(GeneratorSourceConfig config)
    {
        var logger = _services.GetRequiredService<ILogger<H264GeneratorProducer>>();
        var encoderDuilder = _services.GetRequiredService<IEncoderBuilder>();

        return new H264GeneratorProducer(config, encoderDuilder, logger);
    }
}
