using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Sources.File;

public class FileSource : IMediaProducer
{
    private bool _isDisposed;
    private IPublishingChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private readonly ILogger<FileSource> _logger;

    // Какие треки публикуем (объявленные продьюсером) и какой трек задаёт темп (якорь).
    private readonly HashSet<int> _trackIndices;
    private readonly int _primaryTrackIndex;

    // Состояние realtime-пейсинга. База устанавливается по первому пакету якорного трека.
    private long _paceBaseTicks = -1;
    private TimeSpan _paceBasePts;
    // Защита от аномальных скачков PTS (разрывы/перемотка) — не спим дольше, чем нужно.
    private static readonly TimeSpan MaxPaceSleep = TimeSpan.FromSeconds(5);

    private readonly IDemuxerFile _demuxer;
    private readonly Stream? _stream;

    public string Path { get; init; }
    public IReadOnlyList<MediaTrack> Tracks { get; }

    public FileSource(string path, IDemuxerFile demuxer, ILogger<FileSource> logger, Stream? stream = null)
    {
        Path = path;
        _demuxer = demuxer;
        _logger = logger;
        _stream = stream;
        Tracks = _demuxer.Tracks;

        if (!Tracks.Any(s => s.MediaType == MediaType.Video))
            throw new InvalidOperationException("No video stream found in the file");

        // Индексы объявленных треков — публикуем только их пакеты.
        _trackIndices = [.. Tracks.Select(t => t.Index)];

        // Якорь пейсинга: видео-трек, если он есть; иначе первый трек (аудио-only).
        _primaryTrackIndex = Tracks.FirstOrDefault(t => t.MediaType == MediaType.Video)?.Index
                             ?? Tracks[0].Index;
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _demuxer.Dispose();
        _stream?.Dispose();
        _isDisposed = true;
    }


    async Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
    {
        _channel = channel;
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runTask = Task.Factory.StartNew(
            () => RunLoop(_runCts.Token),
            _runCts.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        _logger.LogInformation(
            "File Source started on '{Path}' ({CodecType})",
            Path, Tracks.First().CodecType);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        { _runCts?.Cancel(); }
        catch (ObjectDisposedException) { }

        if (_runTask != null)
        {
            try
            { await _runTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Generator stop wait failed"); }
        }
        Dispose();
        _channel = null;
    }

    private async Task RunLoop(CancellationToken ct)
    {
        var primaryTrack = Tracks.First(t => t.Index == _primaryTrackIndex);

        await foreach (var pkt in _demuxer.ReadPacketsAsync(ct).WithCancellation(ct))
        {
            if (_channel == null)
                break;

            try
            {
                // Публикуем только объявленные/поддерживаемые треки.
                if (pkt.CodecType == CodecType.NONE || !_trackIndices.Contains(pkt.StreamIndex))
                {
                    pkt.Dispose();
                    continue;
                }

                // Realtime-пейсинг с якорем на видео (или на единственном треке, если аудио-only):
                // ждём только перед пакетами якорного трека. Пакеты остальных треков
                // (аудио/субтитры, которые демуксер часто отдаёт «пачкой вперёд») публикуем
                // сразу — они «едут» вместе с текущим видео-окном и не тормозят темп.
                if (pkt.StreamIndex == _primaryTrackIndex)
                {
                    await PaceAsync(pkt.Timestamp, ct);
                }

                // Передаём канал «как есть»: refcount=1 от Create() уйдёт к каналу,
                // канал сам распределит +1 на каждого подписчика.
                _channel.Publish(pkt);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to publish packet from file source");
                break;
            }
        }
    }

    /// <summary>
    /// Выждать до момента презентации <paramref name="pts"/> относительно стартовой
    /// точки (первый пакет якорного трека = wall-clock 0). Так пакеты якоря уходят в
    /// канал в реальном времени, имитируя live-трансляцию.
    /// </summary>
    private async Task PaceAsync(TimeSpan pts, CancellationToken ct)
    {
        if (_paceBaseTicks < 0)
        {
            // Первый якорный пакет задаёт нулевую точку отсчёта.
            _paceBaseTicks = Stopwatch.GetTimestamp();
            _paceBasePts = pts;
            return;
        }

        var target = pts - _paceBasePts; // желаемое прошедшее время
        var elapsed = Stopwatch.GetElapsedTime(_paceBaseTicks); // фактически прошедшее
        var wait = target - elapsed;

        if (wait <= TimeSpan.Zero)
            return; // мы уже отстаём — публикуем без задержки (догоняем)

        if (wait > MaxPaceSleep)
            wait = MaxPaceSleep; // защита от аномальных скачков PTS (разрыв/перемотка)

        await Task.Delay(wait, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await ((IMediaProducer)this).StopAsync(CancellationToken.None).ConfigureAwait(false);
        _runCts?.Dispose();
        _runCts = null;
    }
}
