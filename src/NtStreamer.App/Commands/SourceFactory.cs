using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Infrastructure.Contracts;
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

    public Task<IMediaProducer> CreateAsync(SourceConfig config, CancellationToken cancellationToken = default) => config switch
    {
        FileSourceConfig fsc => CreateFileSourceAsync(fsc, cancellationToken),
        GeneratorSourceConfig gsc => Task.FromResult(CreateGenerator(gsc)),
        _ => throw new ArgumentException($"Unknown source config type: {config.GetType().Name}")
    };

    private async Task<IMediaProducer> CreateFileSourceAsync(FileSourceConfig config, CancellationToken cancellationToken)
    {
        var logger = _services.GetRequiredService<ILogger<FileSource>>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();
        var demuxerFactory = _services.GetRequiredService<IFileDemuxerFactory>();
        var metricsSink = _services.GetRequiredService<IMetricsSink>();

        // Файл из медиахранилища задаётся StorageFileId: открываем поток через хранилище.
        if (config.StorageFileId is Guid storageId)
        {
            var storage = _services.CreateAsyncScope().ServiceProvider.GetRequiredService<IFileStorageRepository>();
            Stream stream = await storage.DownloadAsync(storageId, cancellationToken);

            try
            {
                var demuxer = demuxerFactory.Create(stream);
                return new FileSource(config.Path, demuxer, logger, stream, config.Transcoding, loggerFactory, metricsSink);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        // Прямой путь на диске — обратная совместимость с прежним способом указания файла.
        var fileDemuxer = demuxerFactory.Create(config.FilePath);
        return new FileSource(config.Path, fileDemuxer, logger, stream: null, config.Transcoding, loggerFactory, metricsSink);
    }

    private IMediaProducer CreateGenerator(GeneratorSourceConfig config)
    {
        var logger = _services.GetRequiredService<ILogger<VideoGeneratorProducer>>();
        var encoderBuilder = _services.GetRequiredService<IEncoderBuilder>();
        var metricsSink = _services.GetRequiredService<IMetricsSink>();

        return new VideoGeneratorProducer(config, encoderBuilder, logger, metricsSink);
    }
}
