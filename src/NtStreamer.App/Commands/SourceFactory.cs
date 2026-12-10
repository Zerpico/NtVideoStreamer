using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Devices;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Infrastructure.Contracts;
using NtStreamer.Sources.Device;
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
        DeviceSourceConfig dsc => CreateDeviceSourceAsync(dsc, cancellationToken),
        _ => throw new ArgumentException($"Unknown source config type: {config.GetType().Name}")
    };

    private async Task<IMediaProducer> CreateFileSourceAsync(FileSourceConfig config, CancellationToken cancellationToken)
    {
        var logger = _services.GetRequiredService<ILogger<FileSource>>();
        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();
        var demuxerFactory = _services.GetRequiredService<IFileDemuxerFactory>();
        var metricsSink = _services.GetRequiredService<IMetricsSink>();

        // Файл из медиахранилища задаётся StorageFileId: открываем поток через хранилище.
        if (config.StorageFileId is { } storageId)
        {
            Stream stream;
            await using (var scope = _services.CreateAsyncScope())
            {
                var storage = scope.ServiceProvider.GetRequiredService<IFileStorageRepository>();
                stream = await storage.DownloadAsync(storageId, cancellationToken);
            }

            try
            {
                var demuxer = demuxerFactory.Create(stream);
                return new FileSource(config.Path, demuxer, logger, stream, config.Transcoding, loggerFactory, metricsSink);
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }
        }

        // Прямой путь на диске - только легаси-конфиг из server_config.json: через API он уже
        // не приходит (в контракте поля нет), а новые каналы всегда создаются по StorageFileId.
        // Предупреждение сигналит, что легаси ещё в ходу и пора его перевыбрать.
#pragma warning disable CS0618
        if (string.IsNullOrWhiteSpace(config.FilePath))
        {
            throw new InvalidOperationException(
                $"Источник '{config.Path}' не указывает ни файл хранилища (StorageFileId), ни путь к файлу.");
        }

        logger.LogWarning(
            "Канал '{Path}' использует устаревший FilePath ('{FilePath}'); файл следует взять из медиахранилища (StorageFileId)",
            config.Path, config.FilePath);

        var fileDemuxer = demuxerFactory.Create(config.FilePath);
#pragma warning restore CS0618
        return new FileSource(config.Path, fileDemuxer, logger, stream: null, config.Transcoding, loggerFactory, metricsSink);
    }

    private IMediaProducer CreateGenerator(GeneratorSourceConfig config)
    {
        var logger = _services.GetRequiredService<ILogger<VideoGeneratorProducer>>();
        var encoderBuilder = _services.GetRequiredService<IEncoderBuilder>();
        var metricsSink = _services.GetRequiredService<IMetricsSink>();

        return new VideoGeneratorProducer(config, encoderBuilder, logger, metricsSink);
    }

    /// <summary>
    /// Ошибка самого конфига или открытое другим источником устройство не дают создать источник.
    /// Неподходящее устройство только пишется в лог: источник всё равно запускается и ждёт устройство, переподключаясь.
    /// </summary>
    /// <exception cref="CaptureDeviceBusyException"/>
    private async Task<IMediaProducer> CreateDeviceSourceAsync(DeviceSourceConfig config, CancellationToken cancellationToken)
    {
        var devices = _services.GetRequiredService<ICaptureDeviceService>();
        foreach (var id in new[] { config.VideoDeviceId, config.AudioDeviceId })
        {
            if (id is not null && devices.IsBusy(id))
            {
                var name = (await devices.GetDevicesAsync(cancellationToken))
                    .FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;
                throw CaptureDeviceBusyException.InUse(name);
            }
        }

        var loggerFactory = _services.GetRequiredService<ILoggerFactory>();
        try
        {
            if (await DeviceSourceValidator.ValidateAsync(config, devices, cancellationToken) is { } problem)
                loggerFactory.CreateLogger<SourceFactory>().LogWarning("Channel '{Path}': {Problem}", config.Path, problem.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggerFactory.CreateLogger<SourceFactory>().LogWarning(ex, "Channel '{Path}': devices were not checked", config.Path);
        }

        return new DeviceSource(config, devices, _services.GetRequiredService<IEncoderBuilder>(), loggerFactory,
            _services.GetRequiredService<IMetricsSink>());
    }
}
