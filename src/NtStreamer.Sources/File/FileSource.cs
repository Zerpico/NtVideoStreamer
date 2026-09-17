using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Transcoder;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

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
    private readonly IMetricsSink? _metricsSink;

    // Опциональное транскодирование: streamIndex -> транскодер. Пусто в режиме passthrough.
    private readonly Dictionary<int, ITranscoder> _transcoders = new();

    public string Path { get; init; }
    public IReadOnlyList<MediaTrack> Tracks { get; }

    public FileSource(
        string path,
        IDemuxerFile demuxer,
        ILogger<FileSource> logger,
        Stream? stream = null,
        TranscodingConfig? transcoding = null,
        ILoggerFactory? loggerFactory = null,
        IMetricsSink? metricsSink = null)
    {
        Path = path;
        _demuxer = demuxer;
        _logger = logger;
        _stream = stream;
        _metricsSink = metricsSink;

        var sourceTracks = _demuxer.Tracks;

        if (!sourceTracks.Any(s => s.MediaType == MediaType.Video))
            throw new InvalidOperationException("No video stream found in the file");

        Tracks = BuildTracks(sourceTracks, transcoding, loggerFactory);

        // Индексы объявленных треков — публикуем только их пакеты.
        _trackIndices = [.. Tracks.Select(t => t.Index)];

        // Якорь пейсинга: видео-трек, если он есть; иначе первый трек (аудио-only).
        _primaryTrackIndex = Tracks.FirstOrDefault(t => t.MediaType == MediaType.Video)?.Index
                             ?? Tracks[0].Index;
    }

    /// <summary>
    /// Builds the published track list. In passthrough mode this is exactly the demuxer's tracks; when transcoding is
    /// enabled, tracks that get transcoded are replaced with their target-codec descriptor while their stream index is
    /// preserved, so packet routing and A/V pacing are unaffected.
    /// </summary>
    private IReadOnlyList<MediaTrack> BuildTracks(
        IReadOnlyList<MediaTrack> sourceTracks,
        TranscodingConfig? transcoding,
        ILoggerFactory? loggerFactory)
    {
        if (transcoding == null || loggerFactory == null)
            return sourceTracks;

        var factory = new TranscoderFactory(loggerFactory);
        var result = new List<MediaTrack>(sourceTracks.Count);

        foreach (var track in sourceTracks)
        {
            try
            {
                var transcoder = factory.TryCreate(track, transcoding, out var outputTrack, _metricsSink, Path);
                if (transcoder != null)
                {
                    _transcoders[transcoder.StreamIndex] = transcoder;
                    result.Add(outputTrack);
                    _logger.LogInformation("Track {Index}: transcoding {Source} -> {Target}",
                        track.Index, track.CodecType, transcoder.TargetCodec);
                }
                else
                {
                    result.Add(track);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Track {Index}: transcoder creation failed, passing through", track.Index);
                result.Add(track);
            }
        }

        return result;
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        foreach (var transcoder in _transcoders.Values)
            transcoder.Dispose();
        _transcoders.Clear();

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
        // Ручное перечисление, чтобы замерить длительность чтения каждого пакета (время
        // MoveNextAsync демуксера) и эмитить SourceReadMetric — без работы по подсчёту в источнике.
        await using var enumerator = _demuxer.ReadPacketsAsync(ct).GetAsyncEnumerator(ct);

        while (true)
        {
            var readStart = Stopwatch.GetTimestamp();
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (OperationCanceledException) { break; }
            if (!hasNext)
                break;
            var readDurationTicks = Stopwatch.GetTimestamp() - readStart;

            var pkt = enumerator.Current;

            if (_channel == null)
            {
                pkt.Dispose();
                break;
            }

            try
            {
                // Публикуем только объявленные/поддерживаемые треки.
                if (pkt.CodecType == CodecType.NONE || !_trackIndices.Contains(pkt.StreamIndex))
                {
                    pkt.Dispose();
                    continue;
                }

                // Факт чтения пакета источником (стадия Source). Байты/битрейт/скорость выведет агрегатор.
                _metricsSink?.Record(new SourceReadMetric
                {
                    Channel = Path,
                    TrackIndex = pkt.StreamIndex,
                    TimestampTicks = Stopwatch.GetTimestamp(),
                    Bytes = pkt.DataLength,
                    ReadDurationTicks = readDurationTicks
                });

                if (_transcoders.TryGetValue(pkt.StreamIndex, out var transcoder))
                {
                    // Режим транскодирования: вход декодируется, (опц.) фильтруется и кодируется.
                    // Один входной пакет может дать 0..N выходных.
                    IReadOnlyList<PooledMediaPacket> outputs;
                    try
                    {
                        outputs = transcoder.Process(pkt, ct);
                    }
                    finally
                    {
                        pkt.Dispose();
                    }

                    foreach (var outPkt in outputs)
                        await PublishPacedAsync(outPkt, ct);
                }
                else
                {
                    // Passthrough: refcount=1 от Create() уходит каналу как есть.
                    await PublishPacedAsync(pkt, ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to publish packet from file source");
                break;
            }
        }

        FlushTranscoders(ct);
    }

    /// <summary> Drains any packets buffered inside the transcoders at end-of-stream. </summary>
    private void FlushTranscoders(CancellationToken ct)
    {
        if (_transcoders.Count == 0 || _channel == null)
            return;

        foreach (var transcoder in _transcoders.Values)
        {
            try
            {
                foreach (var outPkt in transcoder.Flush(ct))
                    _channel.Publish(outPkt);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to flush transcoder for stream {Index}", transcoder.StreamIndex);
            }
        }
    }

    /// <summary>
    /// Публикует пакет в канал, выдерживая realtime-темп по якорному треку. Пейсинг выполняется
    /// НЕПОСРЕДСТВЕННО перед публикацией (после демукса и, при транскодировании, после кодирования),
    /// поэтому потраченное на транскод wall-clock время автоматически учитывается: <see cref="PaceAsync"/>
    /// сравнивает целевой PTS с реально прошедшим временем (Stopwatch), а не «сколько ещё спать».
    /// </summary>
    private async Task PublishPacedAsync(PooledMediaPacket packet, CancellationToken ct)
    {
        if (packet.StreamIndex == _primaryTrackIndex)
            await PaceAsync(packet.Timestamp, ct);

        _channel!.Publish(packet);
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
