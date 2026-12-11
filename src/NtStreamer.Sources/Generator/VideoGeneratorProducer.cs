using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Sources.Generator;

/// <summary>
/// Генератор тестового видео-потока. Поддерживает H.264, H.265, H.266 (VVC), VP8, VP9,
/// MPEG-2, MPEG-4; без VideoCodec в конфиге берётся H.264
/// поднимает фоновый поток, который рисует кадры в реальном времени и публикует их в канал
/// </summary>
public sealed class VideoGeneratorProducer : IMediaProducer
{
    private readonly ILogger<VideoGeneratorProducer> _logger;
    private readonly CodecType _codecType;

    private VideoRealTimeGenerator? _generator;
    private IPublishingChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private int _stopRequested;
    private readonly GeneratorSourceConfig _config;
    private readonly IEncoderBuilder _encoderBuilder;
    private readonly IMetricsSink? _metricsSink;

    private readonly MediaTrack[] _tracks;

    public string Path { get; init; }

    private const int VideoTrackIndex = 0;

    private static readonly CodecType[] SupportedCodecs =
    [
        CodecType.H264, CodecType.HEVC, CodecType.VVC,
        CodecType.VP8, CodecType.VP9,
        CodecType.MPEG2VIDEO, CodecType.MPEG4,
        CodecType.MJPEG
    ];

    public VideoGeneratorProducer(GeneratorSourceConfig config,
        IEncoderBuilder encoderBuilder,
        ILogger<VideoGeneratorProducer>? logger = null,
        IMetricsSink? metricsSink = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(config.Path);

        _config = config;
        _metricsSink = metricsSink;
        _codecType = config.VideoCodec ?? CodecType.H264;

        if (Array.IndexOf(SupportedCodecs, _codecType) < 0)
        {
            throw new ArgumentException(
                $"Unsupported video codec '{_codecType}' for generator. " +
                $"Supported: {string.Join(", ", SupportedCodecs)}");
        }

        // Защита от конфига, записанного в обход API: продьюсер не должен выделять
        // гигабайты под кадр или делить на нулевой FPS.
        if (config.Width is < GeneratorLimits.MinSide or > GeneratorLimits.MaxSide ||
            config.Height is < GeneratorLimits.MinSide or > GeneratorLimits.MaxSide)
        {
            throw new ArgumentException(
                $"Generator size {config.Width}x{config.Height} is outside " +
                $"{GeneratorLimits.MinSide}..{GeneratorLimits.MaxSide}.",
                nameof(config));
        }

        if (config.Width % 2 != 0 || config.Height % 2 != 0)
        {
            throw new ArgumentException(
                $"Generator size {config.Width}x{config.Height} must be even (YUV 4:2:0).",
                nameof(config));
        }

        if (config.Fps is < GeneratorLimits.MinFps or > GeneratorLimits.MaxFps)
        {
            throw new ArgumentException(
                $"Generator frame rate {config.Fps} is outside {GeneratorLimits.MinFps}..{GeneratorLimits.MaxFps}.",
                nameof(config));
        }

        Path = _config.Path.Trim('/').Trim('\\');
        _encoderBuilder = encoderBuilder;
        _logger = logger ?? NullLogger<VideoGeneratorProducer>.Instance;

        MediaTrack videoTrack = CreateTrack(_codecType);
        _tracks = new MediaTrack[] { videoTrack };
    }

    private MediaTrack CreateTrack(CodecType codecType)
    {
        return TrackFactory.CreateVideoTrack(codecType, VideoTrackIndex, "trackID=0");
    }

    Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
    {
        channel.InitializeTracks(_tracks);
        _channel = channel;
        _generator = new VideoRealTimeGenerator(
            _encoderBuilder.CreateVideoEncoder(_codecType, _config.Width, _config.Height, _config.Fps,
                bitrate: _config.Bitrate, maxBitrate: _config.MaxBitrate, quality: _config.Quality),
            _config.Pattern,
            _logger);

        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runTask = Task.Factory.StartNew(
            () => RunLoop(_runCts.Token),
            _runCts.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        _logger.LogInformation(
            "Video generator started on '{Path}' ({W}x{H}@{Fps}, codec={Codec})",
            Path, _config.Width, _config.Height, _config.Fps, _codecType);

        return Task.CompletedTask;
    }

    private async Task RunLoop(CancellationToken ct)
    {
        VideoRealTimeGenerator generator = _generator!;
        IPublishingChannel channel = _channel!;
        long published = 0;
        using var timeline = new NtStreamer.Core.MediaTimestampNormalizer(new[] { VideoTrackIndex });

        try
        {
            while (!ct.IsCancellationRequested)
            {
                IReadOnlyList<PooledMediaPacket> packets;
                var encodeStart = Stopwatch.GetTimestamp();
                try
                {
                    packets = generator.GetNextPackets();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Video generator '{Path}' failed", Path);
                    throw;
                }

                foreach (var pkt in packets)
                {
                    pkt.StreamIndex = VideoTrackIndex;

                    // Генератор = энкодер: GetNextPackets рисует и кодирует кадр. Эмитим EncodeMetric
                    // (байты результата + длительность). Source-стадии нет - генератор не читает извне.
                    _metricsSink?.Record(new EncodeMetric
                    {
                        Channel = Path,
                        TrackIndex = VideoTrackIndex,
                        TimestampTicks = Stopwatch.GetTimestamp(),
                        Bytes = pkt.DataLength,
                        DurationTicks = Stopwatch.GetTimestamp() - encodeStart
                    });

                    if (timeline.Push(pkt))
                    {
                        while (timeline.TryRead(out var normalized))
                            channel.Publish(normalized!);
                    }

                    if (++published % 100 == 0)
                    {
                        _logger.LogDebug("Generator '{Path}' published {Count} packets", Path, published);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Generator '{Path}' stopped", Path);
            channel.ReportStatus(new(ChannelPhase.Stopped, ChannelProblem.From(ex)));
        }
        finally
        {
            _logger.LogInformation("Video generator '{Path}' stopped (total {Count} packets)", Path, published);
        }

        await Task.CompletedTask;
    }

    /// <summary>
    /// Останавливает генерацию. Ресурсы (энкодер) не освобождает - это делает
    /// <see cref="DisposeAsync"/>. Повторный вызов безопасен.
    /// </summary>
    async Task IMediaProducer.StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopRequested, 1) == 0)
        {
            try
            {
                if (_runCts is { } cts)
                    await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException) { }
        }

        if (_runTask != null)
        {
            try
            {
                await _runTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Generator stop wait failed"); }
        }

        _channel = null;
    }

    /// <summary>Полная очистка: останавливает генерацию и освобождает энкодер/CTS.</summary>
    public async ValueTask DisposeAsync()
    {
        await ((IMediaProducer)this).StopAsync(CancellationToken.None).ConfigureAwait(false);

        _generator?.Dispose();
        _generator = null;

        _runCts?.Dispose();
        _runCts = null;
    }
}
