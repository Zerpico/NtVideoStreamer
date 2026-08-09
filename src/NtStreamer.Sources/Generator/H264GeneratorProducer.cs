using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;


namespace NtStreamer.Sources.Generator;

/// <summary>
/// Тонкая обёртка вокруг <see cref="H264RealTimeGenerator"/>, которая делает из него
/// полноценного <see cref="IMediaProducer"/> для <c>StreamingCore</c>.
///
/// Что делает:
///   * декларирует один видео-трек H.264 (index = 0);
///   * на StartAsync поднимает фоновый поток, который в реальном времени
///     генерирует кадры (генератор сам спит до нужного PTS) и публикует их
///     в привязанный <see cref="MediaChannel"/>.
///
/// Использование:
/// <code>
/// var producer = new H264GeneratorProducer("/live/ch0", 640, 480, 25);
/// await streamingCore.AttachProducerAsync(producer, ct);
/// </code>
/// </summary>
public sealed class H264GeneratorProducer : IMediaProducer
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly FrameGeneratorType _pattern;
    private readonly ILogger<H264GeneratorProducer> _logger;

    private H264RealTimeGenerator? _generator;
    private IPublishingChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;

    public string Path { get; init; }
    public IReadOnlyList<MediaTrack> Tracks { get; }

    /// <summary> Типизированный H264-трек (для прямого доступа к SPS/PPS). </summary>
    public H264Track VideoTrack { get; }

    private const int VideoTrackIndex = 0;

    public H264GeneratorProducer(string path, int width, int height, int fps,
        FrameGeneratorType pattern = FrameGeneratorType.Box,
        ILogger<H264GeneratorProducer>? logger = null)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path required", nameof(path));
        if (fps <= 0) throw new ArgumentOutOfRangeException(nameof(fps));

        Path = path.Trim('/').Trim('\\');
        _width = width;
        _height = height;
        _fps = fps;
        _pattern = pattern;
        _logger = logger ?? NullLogger<H264GeneratorProducer>.Instance;

        // Создаём типизированный H264-трек. SPS/PPS подтянутся inband из первого keyframe
        // (MediaChannel вызовет TryUpdateFromAccessUnit на каждом пакете).
        VideoTrack = new H264Track
        {
            Index = VideoTrackIndex,
            TrackId = "trackID=0",
            TimebaseNum = 1,
            TimebaseDen = 90000,
            PacketizationMode = 1,
        };
        Tracks = new MediaTrack[] { VideoTrack };
    }


    Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
    {
        _channel = channel;
        _generator = new H264RealTimeGenerator(_width, _height, _fps, _pattern);

        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Генератор блокирующий (Thread.Sleep/SpinWait), поэтому LongRunning =>
        // выделенный thread, чтобы не отъедать ThreadPool.
        _runTask = Task.Factory.StartNew(
            () => RunLoop(_runCts.Token),
            _runCts.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        _logger.LogInformation(
            "H264 generator started on '{Path}' ({W}x{H}@{Fps}, pattern {Pattern})",
            Path, _width, _height, _fps, _pattern);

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
                // Блокирующий вызов: внутри генератор сам выжидает до нужного PTS.
                PooledMediaPacket? pkt;
                try
                {
                    pkt = generator.GetNextPacket();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "H264 generator '{Path}' failed", Path);
                    break;
                }

                if (pkt == null) continue; // кодер ничего не отдал — попробуем следующий тик

                // Указываем индекс трека, к которому относится пакет.
                pkt.StreamIndex = VideoTrackIndex;

                // Передаём канал «как есть»: refcount=1 от Create() уйдёт к каналу,
                // канал сам распределит +1 на каждого подписчика.
                channel.Publish(pkt);

                if ((++published % 100) == 0)
                {
                    _logger.LogDebug("Generator '{Path}' published {Count} packets", Path, published);
                }
            }
        }
        catch (OperationCanceledException) { /* normal stop */ }
        finally
        {
            _logger.LogInformation("H264 generator '{Path}' stopped (total {Count} packets)", Path, published);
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


