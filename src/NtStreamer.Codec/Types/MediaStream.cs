using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Types;

internal unsafe class MediaStream : UnsafeWrapper<AVStream>
{
    private readonly TimeSpan? _durationFormatContext;
    private readonly TimeSpan? _startTimeFormatContext;
    public int StreamIndex => Pointer->index;
    public AVRational Timebase => Pointer->time_base;
    public long BitRate => Pointer->codecpar->bit_rate;
    public string Codec => ffmpeg.avcodec_get_name(Pointer->codecpar->codec_id);
    public AVCodecID CodecId => Pointer->codecpar->codec_id;
    public TimeSpan StartTime => Pointer->start_time != ffmpeg.AV_NOPTS_VALUE ? TimeSpan.FromMilliseconds(Pointer->start_time * ffmpeg.av_q2d(Pointer->time_base) * 1000.0) : _startTimeFormatContext ?? TimeSpan.Zero;
    public TimeSpan Duration => Pointer->duration != ffmpeg.AV_NOPTS_VALUE ? TimeSpan.FromMilliseconds(Pointer->duration * ffmpeg.av_q2d(Pointer->time_base) * 1000.0) : _durationFormatContext ?? TimeSpan.Zero;
    public AVCodecParameters* CodecPair => Pointer->codecpar;
    public byte* ExtraData => CodecPair->extradata;
    public int ExtraDataSize => CodecPair->extradata_size;
    public AVMediaType CodecType => CodecPair->codec_type;
    internal MediaStream(AVStream* pointer, TimeSpan? durationFormatContext = null, TimeSpan? startTimeFormatContext = null) : base(pointer)
    {
        _durationFormatContext = durationFormatContext;
        _startTimeFormatContext = startTimeFormatContext;
    }

    protected override void OnDisposing()
    {
    }
}

internal unsafe class VideoStream : MediaStream
{
    public double Fps
    {
        get
        {
            // r_frame_rate у VP8/VP9/WebM часто нулевой или недостоверный — берём первое
            // валидное из r_frame_rate → avg_frame_rate → guessed.
            foreach (var rate in new[] { Pointer->r_frame_rate, Pointer->avg_frame_rate, GuessedFrameRate })
            {
                if (rate.num > 0 && rate.den > 0)
                {
                    var fps = ffmpeg.av_q2d(rate);
                    if (fps is > 0 and < 1000)
                        return fps;
                }
            }
            return 0;
        }
    }
    public AVRational AvgFrameRate => Pointer->avg_frame_rate;
    public AVRational FrameRate => CodecPair->framerate;
    public AVRational RealFrameRate => Pointer->r_frame_rate;
    public AVRational GuessedFrameRate => ffmpeg.av_guess_frame_rate(null, Pointer, null); // both format and frame are unused!

    public int Width => CodecPair->width;
    public int Height => CodecPair->height;
    public AVPixelFormat PixelFormat => (AVPixelFormat)CodecPair->format;
    internal VideoStream(AVStream* pointer, TimeSpan? durationFormatContext = null, TimeSpan? startTimeFormatContext = null) : base(pointer, durationFormatContext, startTimeFormatContext)
    {
    }
}

internal unsafe class AudioStream : MediaStream
{
    public int BlockAlign => CodecPair->block_align;
    public AVChannelLayout ChannelLayout => CodecPair->ch_layout;
    public int FrameSize => CodecPair->frame_size;
    public int InitPad => CodecPair->initial_padding;
    public AVSampleFormat SampleFormat => (AVSampleFormat)CodecPair->format;
    public int SampleRate => CodecPair->sample_rate;
    public int SeekPreRoll => CodecPair->seek_preroll;
    public int Channels => CodecPair->ch_layout.nb_channels;
    internal AudioStream(AVStream* pointer, TimeSpan? durationFormatContext = null, TimeSpan? startTimeFormatContext = null) : base(pointer, durationFormatContext, startTimeFormatContext)
    {
    }
}