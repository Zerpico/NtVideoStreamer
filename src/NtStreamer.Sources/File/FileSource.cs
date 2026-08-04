using System.Diagnostics;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Helpers;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Sources.FFmpegUtils;
using NtStreamer.Sources.Types;

namespace NtStreamer.Sources.File;

public class FileSource : IMediaProducer
{
    private static readonly Dictionary<string, string> _videoFormatOpt = new()
    {
        // General
        { "probesize",          (50 * (long)1024 * 1024).ToString() },
        { "analyzeduration",    (10 * (long)1000 * 1000).ToString() },

        // HTTP
        { "reconnect",          "1" }, // auto reconnect after disconnect before EOF
        { "reconnect_streamed", "1" }, // auto reconnect streamed / non seekable streams (this can cause issues with HLS ts segments - disable this or http_persistent)
        { "reconnect_delay_max","7" }, // max reconnect delay in seconds after which to give up
        { "user_agent",         "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/92.0.4515.159 Safari/537.36" },

        // HLS
        { "http_persistent",    "0" }, // Disables keep alive for HLS - mainly when use reconnect_streamed and non-live HLS streams

        // RTSP
        { "rtsp_transport",     "tcp" },
    };

    private unsafe AVFormatContext* _fmtCtx;
    private unsafe AVPacket* _packet, _filteredPacket;

    private bool _isDisposed;
    private Dictionary<int, IntPtr> _bsfContexts = new();
    private TimeSpan _duration;
    private TimeSpan _startTime;

    // ── Монотонное время при зацикливании файла ───────────────────────────────
    // Времена пакетов из контейнера («сырой» PTS) после перемотки на начало снова
    // идут с ~0. Чтобы поток оставался непрерывным (и видео/аудио НЕ рассинхронились),
    // ко ВСЕМ трекам единообразно прибавляем одно общее смещение _loopOffset.
    // На каждом проходе оно увеличивается на длительность пройденного цикла, поэтому
    // относительный сдвиг между треками сохраняется в точности.
    private TimeSpan _loopOffset = TimeSpan.Zero;
    private TimeSpan _maxRawPtsThisLoop = TimeSpan.Zero;
    private readonly TimeSpan _loopGap;
    private readonly List<MediaStream> _streams = [];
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

    public string Path { get; init; }

    public IReadOnlyList<MediaTrack> Tracks { get; }

    public FileSource(string path, string filePath, ILogger<FileSource>? logger = null)
    {
        _logger = logger ?? NullLogger<FileSource>.Instance;
        Path = path.Trim('/').Trim('\\');
        unsafe
        {
            AVDictionary* avopt = null;
            foreach (var optKv in _videoFormatOpt)
                ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

            fixed (AVFormatContext** fmtCtxPtr = &_fmtCtx)
            {
                ffmpeg.avformat_open_input(fmtCtxPtr, filePath, null, avopt == null ? null : &avopt)
                    .ThrowIfError("An error occurred while opening the file");
            }

            ffmpeg.avformat_find_stream_info(_fmtCtx, null)
                .ThrowIfError("Cannot find stream info");
        }

        FillStreams();
        FillFilters();

        List<MediaTrack> mediaTracks = new();

        var videoStream = _streams.FirstOrDefault(s => s.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (videoStream == null) throw new InvalidOperationException("No video stream found in the file");

        VideoTrack videoTrack;
        if (videoStream.CodecId == AVCodecID.AV_CODEC_ID_H264)
            videoTrack = new H264Track()
            {
                Index = videoStream.StreamIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
                PacketizationMode = 1,
            };
        else if (videoStream.CodecId == AVCodecID.AV_CODEC_ID_HEVC)
            videoTrack = new H265Track()
            {
                Index = videoStream.StreamIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            };
        else
            throw new NotSupportedException($"Video codec {videoStream.CodecId} is not supported");

        mediaTracks.Add(videoTrack);

        // AAC-аудио (если есть): AudioSpecificConfig в mp4 лежит ТОЛЬКО в контейнере
        // (raw AAC AU не содержат его inband), поэтому конфигурируем трек сразу из ExtraData.
        // Inband-обновление (для ADTS-источников) есть в AACTrack.TryUpdateFromAccessUnit.
        var audioStream = _streams.FirstOrDefault(s => s.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO);
        if (audioStream is AudioStream aac && aac.CodecId == AVCodecID.AV_CODEC_ID_AAC)
        {
            var audioTrack = new AACTrack
            {
                Index = aac.StreamIndex,
                TrackId = "trackID=1",
                TimebaseNum = 1,
                TimebaseDen = aac.SampleRate > 0 ? aac.SampleRate : 90000,
            };
            unsafe
            {
                byte[] asc = aac.ExtraDataSize > 0
                    ? new ReadOnlySpan<byte>(aac.ExtraData, aac.ExtraDataSize).ToArray()
                    : Array.Empty<byte>();
                audioTrack.Configure(aac.SampleRate, aac.Channels, asc);
            }
            mediaTracks.Add(audioTrack);
        }

        // Небольшой зазор между циклами проигрывания (≈ один видеокадр), чтобы первый
        // пакет нового прохода был строго позже последнего пакета предыдущего.
        double fps = (videoStream as VideoStream)?.Fps ?? 0;
        _loopGap = fps > 1 ? TimeSpan.FromSeconds(1.0 / fps) : TimeSpan.FromMilliseconds(33);

        // Индексы объявленных треков — публикуем только их пакеты.
        _trackIndices = new HashSet<int>(mediaTracks.Select(t => t.Index));

        // Якорь пейсинга: видео-трек, если он есть; иначе первый трек (аудио-only).
        _primaryTrackIndex = mediaTracks.FirstOrDefault(t => t.MediaType == MediaType.Video)?.Index
                             ?? mediaTracks[0].Index;

        Tracks = mediaTracks;
        unsafe
        {
            _packet = ffmpeg.av_packet_alloc();
            _filteredPacket = ffmpeg.av_packet_alloc();
        }
    }

    public unsafe void Dispose()
    {
        if (_isDisposed) return;
        foreach (var bsf in _bsfContexts)
        {
            AVBSFContext* bsfContext = (AVBSFContext*)bsf.Value;
            if (bsfContext != null)
                ffmpeg.av_bsf_free(&bsfContext);
        }

        if (_fmtCtx != null)
        {
            fixed (AVFormatContext** fmtCtxPtr = &_fmtCtx)
                ffmpeg.avformat_close_input(fmtCtxPtr);
        }

        fixed (AVPacket** p1 = &_packet, p2 = &_filteredPacket)
        {
            ffmpeg.av_packet_free(p1);
            ffmpeg.av_packet_free(p2);
        }
        _isDisposed = true;
    }

    private unsafe void FillStreams()
    {
        if (_streams.Count >= _fmtCtx->nb_streams)
            return;

        _duration = _fmtCtx->duration != ffmpeg.AV_NOPTS_VALUE
            ? _fmtCtx->duration.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;

        _startTime = _fmtCtx->start_time != ffmpeg.AV_NOPTS_VALUE
            ? _fmtCtx->start_time.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;

        int i = _streams.Count;
        for (; i < _fmtCtx->nb_streams; i++)
        {
            var stream = _fmtCtx->streams[i]->codecpar->codec_type switch
            {
                AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStream(_fmtCtx->streams[i], _duration, _startTime),
                AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStream(_fmtCtx->streams[i], _duration, _startTime),
                _ => new MediaStream(_fmtCtx->streams[i], _duration, _startTime)
            };

            //stream.Pointer->discard = AVDiscard.; // disabled by default
            _fmtCtx->streams[i]->discard = AVDiscard.AVDISCARD_NONE;
            _streams.Add(stream);
        }
    }

    private unsafe void FillFilters()
    {
        foreach (var videoStream in _streams.Where(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO))
        {
            // Create a bitstream filter for converting MP4/H.264(5) to Annex B format
            var filterName = videoStream.CodecId switch
            {
                AVCodecID.AV_CODEC_ID_H264 => "h264_mp4toannexb",
                AVCodecID.AV_CODEC_ID_HEVC => "hevc_mp4toannexb",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(filterName))
                continue;

            var bsf = ffmpeg.av_bsf_get_by_name(filterName);
            if (bsf == null)
                continue;

            AVBSFContext* bsfContext = null;

            if (ffmpeg.av_bsf_alloc(bsf, &bsfContext) != 0)
                continue;

            // Copy the codec parameters to the filter context
            if (ffmpeg.avcodec_parameters_copy(bsfContext->par_in, videoStream.CodecPair) != 0)
                throw new FFmpegException("Failed to copy codec parameters to filter.");

            if (ffmpeg.av_bsf_init(bsfContext) != 0)
                throw new FFmpegException("Failed to initialize bitstream filter.");

            _bsfContexts[videoStream.StreamIndex] = (IntPtr)bsfContext;
        }
    }

    public async IAsyncEnumerable<PooledMediaPacket> ReadPacketsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        Queue<PooledMediaPacket> readPackets = new(2);

        while (!token.IsCancellationRequested)
        {
            // Read the next packet from the file (blocking call, but runs in its own task)
            int result;
            unsafe
            {
                result = ffmpeg.av_read_frame(_fmtCtx, _packet);
            }
            if (result < 0)
            {
                if (result == ffmpeg.AVERROR_EOF)
                {
                    unsafe
                    {
                        ffmpeg.av_seek_frame(_fmtCtx, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD);
                    }

                    // Сдвигаем общее смещение на длительность пройденного цикла (+зазор),
                    // ОДИНАКОВО для всех треков — относительный A/V-сдвиг сохраняется, а
                    // времена остаются строго возрастающими (без отката аудио к нулю).
                    var advance = _maxRawPtsThisLoop + _loopGap;
                    if (advance <= TimeSpan.Zero) advance = _loopGap;
                    _loopOffset += advance;
                    _maxRawPtsThisLoop = TimeSpan.Zero;

                    _logger.LogDebug("File '{Path}' looped, new time offset = {Offset}", Path, _loopOffset);
                    continue;
                }
                else
                {
                    Console.WriteLine($"Error reading frame: {result}");
                }
                break;
            }

            IntPtr bsfPtr;
            unsafe
            {
                _bsfContexts.TryGetValue(_packet->stream_index, out bsfPtr);
            }

            if (bsfPtr != IntPtr.Zero)
            {
                unsafe
                {
                    var bsf = (AVBSFContext*)bsfPtr;
                    if (ffmpeg.av_bsf_send_packet(bsf, _packet) != 0)
                    {
                        Console.WriteLine("Failed to send packet to bitstream filter.");
                        ffmpeg.av_packet_unref(_packet);
                        continue;
                    }

                    // Receive the filtered packet (now in Annex B format)
                    while (ffmpeg.av_bsf_receive_packet(bsf, _filteredPacket) == 0)
                    {
                        var ts = NextTimestamp(_filteredPacket->stream_index, _filteredPacket->pts);
                        var codec = _streams[_filteredPacket->stream_index].CodecId;
                        var readPacket = PooledMediaPacket.Create(new ReadOnlySpan<byte>(_filteredPacket->data, _filteredPacket->size),
                            Convert(codec), _filteredPacket->stream_index, ts,
                            (_filteredPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);
                        readPacket.DecodeTimestamp = DecodeTimestamp(_filteredPacket->stream_index, _filteredPacket->dts);

                        ffmpeg.av_packet_unref(_filteredPacket);
                        readPackets.Enqueue(readPacket);
                    }
                }
            }
            else
            {
                unsafe
                {
                    var ts = NextTimestamp(_packet->stream_index, _packet->pts);
                    var codec = _streams[_packet->stream_index].CodecId;
                    var readPacket = PooledMediaPacket.Create(new ReadOnlySpan<byte>(_packet->data, _packet->size),
                        Convert(codec), _packet->stream_index, ts,
                        (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);
                    readPacket.DecodeTimestamp = DecodeTimestamp(_packet->stream_index, _packet->dts);

                    ffmpeg.av_packet_unref(_packet);
                    readPackets.Enqueue(readPacket);
                }
            }

            while (readPackets.Count > 0)
            {
                yield return readPackets.Dequeue();
            }
        }


        while (readPackets.Count > 0)
        {
            readPackets.Dequeue().Dispose();
        }
    }

    private long GetTicksFromPacket(AVRational timebase, long pts)
    {
        var ts = ffmpeg.av_q2d(timebase);
        return (long)(ts * TimeSpan.TicksPerSecond * pts);
    }

    /// <summary>
    /// Вычислить выходное время пакета: «сырой» PTS из контейнера + общее смещение цикла.
    /// Смещение одинаково для всех треков, поэтому A/V-синхронизация сохраняется при
    /// зацикливании файла. Попутно обновляем максимум «сырого» PTS текущего прохода —
    /// он задаёт, на сколько сдвинуть смещение при следующей перемотке.
    /// </summary>
    private TimeSpan NextTimestamp(int streamIndex, long rawPts)
    {
        TimeSpan raw;
        if (rawPts == ffmpeg.AV_NOPTS_VALUE)
            raw = _maxRawPtsThisLoop; // нет PTS — переиспользуем последнее известное время
        else
            raw = MathHelper.ToTimeSpan(rawPts, _streams[streamIndex].Timebase);

        if (raw > _maxRawPtsThisLoop)
            _maxRawPtsThisLoop = raw;

        return raw + _loopOffset;
    }

    /// <summary>
    /// DTS в той же шкале, что и <see cref="NextTimestamp"/>. Отдельным методом, потому что
    /// «максимум PTS за проход» (база для зацикливания) обновляется ТОЛЬКО по PTS: DTS всегда
    /// меньше или равен PTS и сдвинул бы точку склейки назад.
    /// </summary>
    private TimeSpan? DecodeTimestamp(int streamIndex, long rawDts)
    {
        if (rawDts == ffmpeg.AV_NOPTS_VALUE)
            return null;

        return MathHelper.ToTimeSpan(rawDts, _streams[streamIndex].Timebase) + _loopOffset;
    }

    private CodecType Convert(AVCodecID codec)
    {
        return codec switch
        {
            AVCodecID.AV_CODEC_ID_H264 => CodecType.H264,
            AVCodecID.AV_CODEC_ID_HEVC => CodecType.HEVC,
            AVCodecID.AV_CODEC_ID_AAC => CodecType.AAC,
            _ => CodecType.NONE
        };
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
        try { _runCts?.Cancel(); }
        catch (ObjectDisposedException) { }

        if (_runTask != null)
        {
            try { await _runTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Generator stop wait failed"); }
        }
        Dispose();
        _channel = null;
    }

    private async Task RunLoop(CancellationToken ct)
    {
        var primaryTrack = Tracks.First(t => t.Index == _primaryTrackIndex);

        await foreach (var pkt in ReadPacketsAsync(ct).WithCancellation(ct))
        {
            if (_channel == null) break;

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

        var target = pts - _paceBasePts;                      // желаемое прошедшее время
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

