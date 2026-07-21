using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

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
        var logger = _services.GetRequiredService<ILogger<NtStreamer.Sources.File.FileSource>>();
        return new NtStreamer.Sources.File.FileSource(config.Path, config.FilePath, logger);
    }

    private IMediaProducer CreateGenerator(GeneratorSourceConfig config)
    {
        var logger = _services.GetRequiredService<ILogger<NtStreamer.Sources.Generator.H264GeneratorProducer>>();
        return new NtStreamer.Sources.Generator.H264GeneratorProducer(
            config.Path, config.Width, config.Height, config.Fps, logger);
    }
}
