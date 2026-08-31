using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Sources.Generator;

/// <summary>
/// Универсальный генератор тестового видео-потока с поддержкой различных кодеков.
///
/// Поддерживаемые кодеки: H.264, H.265, H.266 (VVC), VP8, VP9, MPEG-2, MPEG-4.
/// Если VideoCodec не указан в конфигурации, используется H.264 для обратной совместимости.
///
/// Что делает:
///   * декларирует один видео-трек с соответствующим кодеком;
///   * на StartAsync поднимает фоновый поток, который в реальном времени
///     генерирует кадры (генератор сам спит до нужного PTS) и публикует их
///     в привязанный MediaChannel.
/// </summary>
public sealed class VideoGeneratorProducer : IMediaProducer
{
    private readonly ILogger<VideoGeneratorProducer> _logger;
    private readonly CodecType _codecType;

    private VideoRealTimeGenerator? _generator;
    private IPublishingChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private readonly GeneratorSourceConfig _config;
    private readonly IEncoderBuilder _encoderBuilder;

    public string Path { get; init; }
    public IReadOnlyList<MediaTrack> Tracks { get; }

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
        ILogger<VideoGeneratorProducer>? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(config.Path);

        _config = config;
        _codecType = config.VideoCodec ?? CodecType.H264;

        if (Array.IndexOf(SupportedCodecs, _codecType) < 0)
            throw new ArgumentException(
                $"Unsupported video codec '{_codecType}' for generator. " +
                $"Supported: {string.Join(", ", SupportedCodecs)}");

        Path = _config.Path.Trim('/').Trim('\\');
        _encoderBuilder = encoderBuilder;
        _logger = logger ?? NullLogger<VideoGeneratorProducer>.Instance;

        var videoTrack = CreateTrack(_codecType);
        Tracks = new MediaTrack[] { videoTrack };
    }

    private MediaTrack CreateTrack(CodecType codecType)
    {
        return codecType switch
        {
            CodecType.H264 => new H264Track
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
                PacketizationMode = 1,
            },
            CodecType.HEVC => new H265Track
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            CodecType.VVC => new VvcTrack
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            CodecType.VP8 => new Vp8Track
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            CodecType.VP9 => new Vp9Track
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            CodecType.MPEG2VIDEO => new Mpeg2Track
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            CodecType.MPEG4 => new Mpeg4Track
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            CodecType.MJPEG => new MjpegTrack
            {
                Index = VideoTrackIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            },
            _ => throw new ArgumentException($"Cannot create track for codec {codecType}")
        };
    }

    Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
    {
        _channel = channel;
        _generator = new VideoRealTimeGenerator(
            _encoderBuilder.CreateVideoEncoder(_codecType, _config.Width, _config.Height, _config.Fps),
            _config.Pattern);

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
        var generator = _generator!;
        var channel = _channel!;
        long published = 0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                PooledMediaPacket? pkt;
                try
                {
                    pkt = generator.GetNextPacket();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Video generator '{Path}' failed", Path);
                    break;
                }

                if (pkt == null) continue;

                pkt.StreamIndex = VideoTrackIndex;
                channel.Publish(pkt);

                if ((++published % 100) == 0)
                {
                    _logger.LogDebug("Generator '{Path}' published {Count} packets", Path, published);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _logger.LogInformation("Video generator '{Path}' stopped (total {Count} packets)", Path, published);
        }

        await Task.CompletedTask;
    }

    async Task IMediaProducer.StopAsync(CancellationToken cancellationToken)
    {
        try { _runCts?.Cancel(); }
        catch (ObjectDisposedException) { }

        if (_runTask != null)
        {
            try { await _runTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Generator stop wait failed"); }
        }

        _generator?.Dispose();
        _generator = null;
        _channel = null;
    }

    public async ValueTask DisposeAsync()
    {
        await ((IMediaProducer)this).StopAsync(CancellationToken.None).ConfigureAwait(false);
        _runCts?.Dispose();
        _runCts = null;
    }
}
