using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Transcoder;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;
using NtStreamer.Core;

namespace NtStreamer.Sources.File;

public class FileSource : IMediaProducer
{
    private int _disposed;
    private int _stopRequested;
    private IPublishingChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private MediaTimestampNormalizer? _timeline;
    private bool _startupIncompleteLogged;
    private readonly ILogger<FileSource> _logger;

    // Какие треки публикуем (объявленные продьюсером) и какой трек задаёт темп (якорь).
    private readonly HashSet<int> _trackIndices;
    private readonly int _primaryTrackIndex;

    // Состояние realtime-пейсинга. База устанавливается по первому пакету якорного трека.
    private long _paceBaseTicks = -1;
    private TimeSpan _paceBasePts;
    // Защита от аномальных скачков PTS (разрывы/перемотка) - не спим дольше, чем нужно.
    private static readonly TimeSpan MaxPaceSleep = TimeSpan.FromSeconds(5);

    private readonly IDemuxerFile _demuxer;
    private readonly Stream? _stream;
    private readonly IMetricsSink? _metricsSink;

    // Опциональное транскодирование: streamIndex -> транскодер. Пусто в режиме passthrough.
    private readonly Dictionary<int, ITranscoder> _transcoders = new();

    private readonly IReadOnlyList<MediaTrack> _tracks = [];

    public string Path { get; init; }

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

        try
        {
            var sourceTracks = _demuxer.Tracks;

            if (sourceTracks.All(s => s.MediaType != MediaType.Video))
                throw new InvalidOperationException("No video stream found in the file");

            _tracks = BuildTracks(sourceTracks, transcoding, loggerFactory);

            // Индексы объявленных треков - публикуем только их пакеты.
            _trackIndices = [.. _tracks.Select(t => t.Index)];

            // Якорь пейсинга: видео-трек, если он есть; иначе первый трек (audio-only).
            _primaryTrackIndex = _tracks.FirstOrDefault(t => t.MediaType == MediaType.Video)?.Index
                                 ?? _tracks[0].Index;
        }
        catch
        {
            // Синхронная очистка: объект ещё никому не отдан, цикла чтения нет.
            DisposeCore();
            throw;
        }
    }

    /// <summary>
    /// Формирует публикуемый список треков. В passthrough это треки демуксера; при
    /// транскодировании трек заменяется на дескриптор целевого кодека, а stream index
    /// сохраняется - чтобы не разъехались routing пакетов и A/V-пейсинг.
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

    private void DisposeCore()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        foreach (var transcoder in _transcoders.Values)
            transcoder.Dispose();
        _transcoders.Clear();

        _demuxer.Dispose();
        _stream?.Dispose();

        _runCts?.Dispose();
        _runCts = null;
    }

    async Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
    {
        channel.InitializeTracks(_tracks);
        _channel = channel;
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runTask = Task.Factory.StartNew(
            () => RunLoop(_runCts.Token),
            _runCts.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        // Цикл чтения живёт отдельным таском: без наблюдателя его падение видно только в StopAsync,
        // то есть обычно никогда. Канал при этом остаётся "в эфире" без пакетов.
        _ = _runTask.ContinueWith(task =>
        {
            if (task.IsFaulted)
            {
                _logger.LogError(task.Exception!.GetBaseException(),
                    "File source '{Path}' read loop failed; the channel stops receiving packets", Path);
                if (Volatile.Read(ref _stopRequested) == 0)
                    channel.ReportStatus(new(ChannelPhase.Stopped, ChannelProblem.From(task.Exception.GetBaseException())));
            }
            else if (task.IsCompletedSuccessfully && Volatile.Read(ref _stopRequested) == 0)
                channel.ReportStatus(new(ChannelPhase.Stopped, new("end_of_stream", "воспроизведение файла завершено")));
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        _logger.LogInformation(
            "File Source started on '{Path}' ({CodecType})",
            Path, _tracks[0].CodecType);
    }

    /// <summary>
    /// Останавливает чтение файла. Ресурсы не освобождает: за это отвечает
    /// <see cref="DisposeAsync"/>. Повторный вызов безопасен и просто дожидается цикла.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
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

        Task? runTask = _runTask;
        if (runTask != null)
        {
            try
            {
                await runTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ожидание прервали по токену: DisposeAsync потом дождётся с None.
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "File source stop wait failed");
            }
        }

        _channel = null;
    }

    private async Task RunLoop(CancellationToken ct)
    {
        using var timeline = new MediaTimestampNormalizer(_tracks
            .Where(track => track.MediaType is MediaType.Video or MediaType.Audio)
            .Select(track => track.Index));
        _timeline = timeline;
        // Ручное перечисление, чтобы замерить длительность чтения каждого пакета (время MoveNextAsync демуксера) 
        //  и эмитить SourceReadMetric - без работы по подсчёту в источнике.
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

                    await PublishOutputsAsync(outputs, ct);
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
                throw;
            }
        }

        if (ct.IsCancellationRequested || _channel == null)
            return;

        await FlushTranscodersAsync(ct);
        if (ct.IsCancellationRequested || _channel == null)
            return;

        // Конец файла: дожидаться молчащего трека больше нельзя, но и терять накопленное нельзя.
        var missing = timeline.Complete();
        if (missing.Count > 0)
        {
            _logger.LogWarning(
                "File source '{Path}': tracks [{Tracks}] produced no packets; publishing the rest of the stream",
                Path, string.Join(',', missing));
        }

        await DrainTimelineAsync(ct);
    }

    /// <summary>Докачать буферы транскодеров в конце потока</summary>
    private async Task FlushTranscodersAsync(CancellationToken ct)
    {
        if (_transcoders.Count == 0 || _channel == null)
            return;

        foreach (var transcoder in _transcoders.Values)
        {
            try
            {
                await PublishOutputsAsync(transcoder.Flush(ct), ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to flush transcoder for stream {Index}", transcoder.StreamIndex);
            }
        }
    }

    private async Task PublishOutputsAsync(IReadOnlyList<PooledMediaPacket> outputs, CancellationToken ct)
    {
        var next = 0;
        try
        {
            while (next < outputs.Count)
            {
                // PublishPacedAsync принимает владение даже при ошибке.
                var packet = outputs[next++];
                await PublishPacedAsync(packet, ct);
            }
        }
        finally
        {
            for (; next < outputs.Count; next++)
                outputs[next].ReleaseReference();
        }
    }

    /// <summary>
    /// Публикует пакет, выдерживая realtime-темп по якорному треку
    /// Пейсинг делаем прямо перед публикацией (после демукса и транскода), поэтому время на транскод учитывает сам
    /// </summary>
    private async Task PublishPacedAsync(PooledMediaPacket packet, CancellationToken ct)
    {
        if (!_timeline!.Push(packet))
            return;

        if (_timeline.StartedIncomplete && !_startupIncompleteLogged)
        {
            _startupIncompleteLogged = true;
            _logger.LogWarning(
                "File source '{Path}': starting without waiting for tracks [{Tracks}]; startup buffer limit reached",
                Path, string.Join(',', _timeline.MissingTracks));
        }

        await DrainTimelineAsync(ct);
    }

    private async Task DrainTimelineAsync(CancellationToken ct)
    {
        while (_timeline!.TryRead(out var normalized))
        {
            try
            {
                if (normalized!.StreamIndex == _primaryTrackIndex)
                    await PaceAsync(normalized.DecodeTimestamp ?? normalized.Timestamp, ct);
            }
            catch
            {
                normalized!.ReleaseReference();
                throw;
            }

            _channel!.Publish(normalized!);
        }
    }

    /// <summary>
    /// Ждём до момента презентации pts относительно старта (первый пакет якоря = wall-clock 0).
    /// Так пакеты якоря уходят в канал в реальном времени, имитируя live-трансляцию.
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
            return; // мы уже отстаём - публикуем без задержки (догоняем)

        if (wait > MaxPaceSleep)
            wait = MaxPaceSleep; // защита от аномальных скачков PTS (разрыв/перемотка)

        await Task.Delay(wait, ct);
    }

    /// <summary> Полная очистка гарантированно останавливает читающий цикл </summary>
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        DisposeCore();
    }
}
