using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Demuxer;

internal unsafe sealed class DemuxerFile : IDemuxerFile
{
    private AVFormatContext* _fmtCtx;
    private AvioContextRead? _avioContext = null;
    private AVPacket* _packet, _filteredPacket;

    private bool _isDisposed;
    private Dictionary<int, IntPtr> _bsfContexts = new();
    // private TimeSpan _duration;
    //  private TimeSpan _startTime;

    // Времена пакетов из контейнера (сырой PTS) после перемотки на начало снова
    // идут с ~0. Чтобы поток оставался непрерывным (и видео/аудио не рассинхронились),
    // ко всем трекам прибавляем одно общее смещение _loopOffset.
    // На каждом проходе оно увеличивается на длительность пройденного цикла, поэтому
    // относительный сдвиг между треками сохраняется в точности.
    private TimeSpan _loopOffset = TimeSpan.Zero;
    private TimeSpan _maxRawPtsThisLoop = TimeSpan.Zero;
    private readonly TimeSpan _loopGap;

    private readonly IReadOnlyList<MediaStream> _streams = [];

    public IReadOnlyList<MediaTrack> Tracks { get; private set; }
    public DemuxerFile(AVFormatContext* fmtCtx, AvioContextRead? avioContext = null)
    {
        _fmtCtx = fmtCtx;
        _avioContext = avioContext;

        _streams = FillStreams(_fmtCtx);
        _bsfContexts = FillFilters(_streams);
        Tracks = FillTracks();

        var videoStream = _streams.FirstOrDefault(s => s.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (videoStream == null)
            throw new InvalidOperationException("No video stream found in the file");

        // Небольшой зазор между циклами проигрывания (≈ один видеокадр), чтобы первый
        // пакет нового прохода был строго позже последнего пакета предыдущего.
        double fps = (videoStream as VideoStream)?.Fps ?? 0;
        _loopGap = fps > 1 ? TimeSpan.FromSeconds(1.0 / fps) : TimeSpan.FromMilliseconds(33);

        _packet = ffmpeg.av_packet_alloc();
        _filteredPacket = ffmpeg.av_packet_alloc();
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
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

        _avioContext?.Dispose();
        _isDisposed = true;
    }

    private static IReadOnlyList<MediaStream> FillStreams(AVFormatContext* fmtCtx)
    {
        var streams = new List<MediaStream>((int)fmtCtx->nb_streams);

        var duration = fmtCtx->duration != ffmpeg.AV_NOPTS_VALUE
            ? fmtCtx->duration.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;

        var startTime = fmtCtx->start_time != ffmpeg.AV_NOPTS_VALUE
            ? fmtCtx->start_time.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;

        for (int i = 0; i < fmtCtx->nb_streams; i++)
        {
            var stream = fmtCtx->streams[i]->codecpar->codec_type switch
            {
                AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStream(fmtCtx->streams[i], duration, startTime),
                AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStream(fmtCtx->streams[i], duration, startTime),
                _ => new MediaStream(fmtCtx->streams[i], duration, startTime)
            };

            //stream.Pointer->discard = AVDiscard.; // disabled by default
            fmtCtx->streams[i]->discard = AVDiscard.AVDISCARD_NONE;
            streams.Add(stream);
        }

        return streams;
    }

    private static Dictionary<int, IntPtr> FillFilters(IReadOnlyList<MediaStream> streams)
    {
        var bsfContexts = new Dictionary<int, IntPtr>();
        foreach (var videoStream in streams.Where(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO))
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

            bsfContexts[videoStream.StreamIndex] = (IntPtr)bsfContext;
        }

        return bsfContexts;
    }

    private IReadOnlyList<MediaTrack> FillTracks()
    {
        var mediaTracks = new List<MediaTrack>(_streams.Count);
        foreach (var stream in _streams)
        {
            switch (stream.CodecId)
            {
                //h264 track
                case AVCodecID.AV_CODEC_ID_H264:
                    mediaTracks.Add(new H264Track()
                    {
                        Index = stream.StreamIndex,
                        TrackId = "trackID=0",
                        TimebaseNum = 1,
                        TimebaseDen = 90000,
                        PacketizationMode = 1,
                    });
                    break;
                //h265 track
                case AVCodecID.AV_CODEC_ID_HEVC:
                    mediaTracks.Add(new H265Track()
                    {
                        Index = stream.StreamIndex,
                        TrackId = "trackID=0",
                        TimebaseNum = 1,
                        TimebaseDen = 90000,
                    });
                    break;
                //aac track
                case AVCodecID.AV_CODEC_ID_AAC when stream is AudioStream audiostream:
                    var audioTrack = new AACTrack
                    {
                        Index = stream.StreamIndex,
                        TrackId = "trackID=1",
                        TimebaseNum = 1,
                        TimebaseDen = audiostream.SampleRate > 0 ? audiostream.SampleRate : 90000,
                    };
                    unsafe
                    {
                        byte[] asc = audiostream.ExtraDataSize > 0
                            ? new ReadOnlySpan<byte>(audiostream.ExtraData, audiostream.ExtraDataSize).ToArray()
                            : Array.Empty<byte>();
                        audioTrack.Configure(audiostream.SampleRate, audiostream.Channels, asc);
                    }
                    mediaTracks.Add(audioTrack);
                    break;

                default:
                    //throw new NotSupportedException($"Video codec {stream.CodecId} is not supported");
                    break;
            }
        }
        return mediaTracks;
    }

    /// <summary> Получение от демуксера медиапакетов </summary>
    /// <param name="token"></param>
    /// <returns></returns>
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

                    // Сдвигаем общее смещение на длительность пройденного цикла
                    var advance = _maxRawPtsThisLoop + _loopGap;
                    if (advance <= TimeSpan.Zero)
                        advance = _loopGap;
                    _loopOffset += advance;
                    _maxRawPtsThisLoop = TimeSpan.Zero;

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
}
