using FFmpeg.AutoGen;
using NtStreamer.Codec.Bitstream;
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

    // После перемотки в начало сырой PTS снова идёт с ~0. Чтобы поток был непрерывным
    // (и A/V не разъехались), ко всем трекам прибавляем общий _loopOffset; на каждом
    // проходе он растёт на длительность цикла, так что относительный сдвиг треков точен.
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
                case AVCodecID.AV_CODEC_ID_H264:
                case AVCodecID.AV_CODEC_ID_HEVC:
                case AVCodecID.AV_CODEC_ID_VVC:
                case AVCodecID.AV_CODEC_ID_VP8:
                case AVCodecID.AV_CODEC_ID_VP9:
                case AVCodecID.AV_CODEC_ID_MPEG2VIDEO:
                case AVCodecID.AV_CODEC_ID_MPEG4:
                case AVCodecID.AV_CODEC_ID_MJPEG:
                    if (stream is VideoStream videoStream)
                    {
                        var parameterSets = GetAnnexBParameterSets(stream.StreamIndex);

                        mediaTracks.Add(TrackFactory.CreateVideoTrack(
                            Convert(stream.CodecId), stream.StreamIndex, $"trackID={stream.StreamIndex}", width: videoStream.Width, height: videoStream.Height, fps: videoStream.Fps, parameterSets: parameterSets));
                    }
                    break;
                case AVCodecID.AV_CODEC_ID_AAC when stream is AudioStream audioStream:
                    byte[] asc = audioStream.ExtraDataSize > 0
                        ? new ReadOnlySpan<byte>(audioStream.ExtraData, audioStream.ExtraDataSize).ToArray()
                        : [];
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.AAC, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        audioStream.SampleRate, audioStream.Channels, asc));
                    break;

                case AVCodecID.AV_CODEC_ID_MP3 when stream is AudioStream mp3Stream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.MP3, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        mp3Stream.SampleRate, mp3Stream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_MP2 when stream is AudioStream mp2Stream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.MP2, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        mp2Stream.SampleRate, mp2Stream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_OPUS when stream is AudioStream opusStream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.OPUS, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        opusStream.SampleRate, opusStream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_VORBIS when stream is AudioStream vorbisStream:
                    // extradata Vorbis (xiph-laced 3 заголовка) обязательна для WebM CodecPrivate.
                    if (vorbisStream.ExtraDataSize > 0)
                    {
                        var vorbisExtra = new ReadOnlySpan<byte>(vorbisStream.ExtraData, vorbisStream.ExtraDataSize).ToArray();
                        mediaTracks.Add(TrackFactory.CreateAudioTrack(
                            CodecType.VORBIS, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                            vorbisStream.SampleRate, vorbisStream.Channels, vorbisExtra));
                    }
                    break;

                case AVCodecID.AV_CODEC_ID_PCM_ALAW when stream is AudioStream:
                    mediaTracks.Add(new PcmTrack(CodecType.PCM_ALAW)
                    {
                        Index = stream.StreamIndex,
                        TrackId = $"trackID={stream.StreamIndex}",
                        TimebaseNum = 1,
                        TimebaseDen = 8000,
                    });
                    break;

                case AVCodecID.AV_CODEC_ID_PCM_MULAW when stream is AudioStream:
                    mediaTracks.Add(new PcmTrack(CodecType.PCM_MULAW)
                    {
                        Index = stream.StreamIndex,
                        TrackId = $"trackID={stream.StreamIndex}",
                        TimebaseNum = 1,
                        TimebaseDen = 8000,
                    });
                    break;

                // Telephony / linear audio common on IP cameras. G.726 rate comes from bits_per_coded_sample.
                case AVCodecID.AV_CODEC_ID_ADPCM_G722 when stream is AudioStream g722Stream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.ADPCM_G722, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        g722Stream.SampleRate, g722Stream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_GSM when stream is AudioStream gsmStream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.GSM, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        gsmStream.SampleRate, gsmStream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_PCM_S16LE when stream is AudioStream l16leStream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.PCM_S16LE, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        l16leStream.SampleRate, l16leStream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_PCM_S16BE when stream is AudioStream l16beStream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.PCM_S16BE, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        l16beStream.SampleRate, l16beStream.Channels));
                    break;

                case AVCodecID.AV_CODEC_ID_ADPCM_G726 when stream is AudioStream g726Stream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.ADPCM_G726, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        g726Stream.SampleRate, g726Stream.Channels,
                        bitsPerCodedSample: G726Bits(g726Stream)));
                    break;

                case AVCodecID.AV_CODEC_ID_ADPCM_G726LE when stream is AudioStream g726leStream:
                    mediaTracks.Add(TrackFactory.CreateAudioTrack(
                        CodecType.ADPCM_G726LE, stream.StreamIndex, $"trackID={stream.StreamIndex}",
                        g726leStream.SampleRate, g726leStream.Channels,
                        bitsPerCodedSample: G726Bits(g726leStream)));
                    break;

                case AVCodecID.AV_CODEC_ID_MOV_TEXT:
                    mediaTracks.Add(new TimedTextTrack()
                    {
                        Index = stream.StreamIndex,
                        TrackId = $"trackID={stream.StreamIndex}",
                        TimebaseNum = 1,
                        TimebaseDen = 1000,
                    });
                    break;

                case AVCodecID.AV_CODEC_ID_SUBRIP:
                    mediaTracks.Add(new SubRipTrack()
                    {
                        Index = stream.StreamIndex,
                        TrackId = $"trackID={stream.StreamIndex}",
                        TimebaseNum = 1,
                        TimebaseDen = 1000,
                    });
                    break;

                case AVCodecID.AV_CODEC_ID_WEBVTT:
                    mediaTracks.Add(new WebVttTrack()
                    {
                        Index = stream.StreamIndex,
                        TrackId = $"trackID={stream.StreamIndex}",
                        TimebaseNum = 1,
                        TimebaseDen = 1000,
                    });
                    break;

                default:
                    break;
            }
        }
        return mediaTracks;
    }

    /// <summary>
    /// Annex-B parameter sets (SPS/PPS/VPS) для потока с "mp4toannexb" bsf: после av_bsf_init
    /// par_out.extradata уже в Annex-B, трек парсит напрямую. Без фильтра - пустой массив.
    /// </summary>
    private byte[] GetAnnexBParameterSets(int streamIndex)
    {
        if (!_bsfContexts.TryGetValue(streamIndex, out var bsfPtr) || bsfPtr == IntPtr.Zero)
            return [];

        var bsf = (AVBSFContext*)bsfPtr;
        var parOut = bsf->par_out;
        if (parOut == null || parOut->extradata == null || parOut->extradata_size <= 0)
            return [];

        return new ReadOnlySpan<byte>(parOut->extradata, parOut->extradata_size).ToArray();
    }

    /// <summary>Асинхронно отдаёт медиапакеты, прочитанные демуксером, по мере поступления.</summary>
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
                        var data = new ReadOnlySpan<byte>(_filteredPacket->data, _filteredPacket->size);
                        var isKey = IsKeyframe(codec, data, (_filteredPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0, _filteredPacket->pts);
                        var readPacket = PooledMediaPacket.Create(data,
                            Convert(codec), _filteredPacket->stream_index, ts, isKey);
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
                    var data = new ReadOnlySpan<byte>(_packet->data, _packet->size);
                    var isKey = IsKeyframe(codec, data, (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0, _packet->pts);
                    var readPacket = PooledMediaPacket.Create(data,
                        Convert(codec), _packet->stream_index, ts, isKey);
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
    /// Выходное время пакета = сырой PTS + _loopOffset. Смещение общее для всех треков,
    /// так что A/V-синхронизация не едет при зацикливании. Заодно копим максимум raw PTS
    /// прохода - по нему на следующей перемотке двигаем offset.
    /// </summary>
    private TimeSpan NextTimestamp(int streamIndex, long rawPts)
    {
        TimeSpan raw;
        if (rawPts == ffmpeg.AV_NOPTS_VALUE)
            raw = _maxRawPtsThisLoop; // нет PTS - переиспользуем последнее известное время
        else
            raw = MathHelper.ToTimeSpan(rawPts, _streams[streamIndex].Timebase);

        if (raw > _maxRawPtsThisLoop)
            _maxRawPtsThisLoop = raw;

        return raw + _loopOffset;
    }

    /// <summary>
    /// DTS в той же шкале, что и NextTimestamp. Отдельно, потому что максимум за проход
    /// (база для зацикливания) обновляем только по PTS: DTS <= PTS и сдвинул бы склейку назад.
    /// </summary>
    private TimeSpan? DecodeTimestamp(int streamIndex, long rawDts)
    {
        if (rawDts == ffmpeg.AV_NOPTS_VALUE)
            return null;

        return MathHelper.ToTimeSpan(rawDts, _streams[streamIndex].Timebase) + _loopOffset;
    }

    /// <summary>
    /// Достоверный keyframe. У VP8/VP9 контейнерный AV_PKT_FLAG_KEY врёт (пропуски/ложняки
    /// у части мультиплексоров), GOP-кеш стартует не с keyframe -> "Not all references
    /// available". Поэтому для VP8/VP9 смотрим битстрим, для MJPEG первый кадр (pts<=0),
    /// остальным хватает флага.
    /// </summary>
    private static bool IsKeyframe(AVCodecID codec, ReadOnlySpan<byte> data, bool containerFlag, long pts)
    {
        return codec switch
        {
            AVCodecID.AV_CODEC_ID_VP9 => Vp9FrameParser.IsKeyFrame(data),
            AVCodecID.AV_CODEC_ID_VP8 => Vp8FrameParser.IsKeyFrame(data),
            AVCodecID.AV_CODEC_ID_MJPEG => pts <= 0,
            _ => containerFlag,
        };
    }

    /// <summary>
    /// bits_per_coded_sample для G.726 (2/3/4/5 -> G726-16/24/32/40). Если демуксер не отдал -
    /// считаем из битрейта при 8 kHz.
    /// </summary>
    private static int G726Bits(AudioStream stream)
    {
        var bits = stream.CodecPair->bits_per_coded_sample;
        if (bits is >= 2 and <= 5)
            return bits;

        if (stream.BitRate > 0)
        {
            bits = (int)(stream.BitRate / 8000);
            if (bits is >= 2 and <= 5)
                return bits;
        }

        return 0; // factory defaults to G726-32
    }

    private CodecType Convert(AVCodecID codec)
    {
        return codec switch
        {
            AVCodecID.AV_CODEC_ID_H264 => CodecType.H264,
            AVCodecID.AV_CODEC_ID_HEVC => CodecType.HEVC,
            AVCodecID.AV_CODEC_ID_VVC => CodecType.VVC,
            AVCodecID.AV_CODEC_ID_VP8 => CodecType.VP8,
            AVCodecID.AV_CODEC_ID_VP9 => CodecType.VP9,
            AVCodecID.AV_CODEC_ID_MPEG2VIDEO => CodecType.MPEG2VIDEO,
            AVCodecID.AV_CODEC_ID_MPEG4 => CodecType.MPEG4,
            AVCodecID.AV_CODEC_ID_MJPEG => CodecType.MJPEG,
            AVCodecID.AV_CODEC_ID_AAC => CodecType.AAC,
            AVCodecID.AV_CODEC_ID_MP3 => CodecType.MP3,
            AVCodecID.AV_CODEC_ID_MP2 => CodecType.MP2,
            AVCodecID.AV_CODEC_ID_OPUS => CodecType.OPUS,
            AVCodecID.AV_CODEC_ID_VORBIS => CodecType.VORBIS,
            AVCodecID.AV_CODEC_ID_PCM_ALAW => CodecType.PCM_ALAW,
            AVCodecID.AV_CODEC_ID_PCM_MULAW => CodecType.PCM_MULAW,
            AVCodecID.AV_CODEC_ID_ADPCM_G722 => CodecType.ADPCM_G722,
            AVCodecID.AV_CODEC_ID_ADPCM_G726 => CodecType.ADPCM_G726,
            AVCodecID.AV_CODEC_ID_ADPCM_G726LE => CodecType.ADPCM_G726LE,
            AVCodecID.AV_CODEC_ID_GSM => CodecType.GSM,
            AVCodecID.AV_CODEC_ID_PCM_S16LE => CodecType.PCM_S16LE,
            AVCodecID.AV_CODEC_ID_PCM_S16BE => CodecType.PCM_S16BE,
            AVCodecID.AV_CODEC_ID_MOV_TEXT => CodecType.MOV_TEXT,
            AVCodecID.AV_CODEC_ID_SUBRIP => CodecType.SUBRIP,
            AVCodecID.AV_CODEC_ID_WEBVTT => CodecType.WEBVTT,
            _ => CodecType.NONE
        };
    }
}
