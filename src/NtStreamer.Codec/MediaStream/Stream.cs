using FFmpeg.AutoGen;
using NtStreamer.Codec.Common;

namespace NtStreamer.Codec.MediaStream;

public enum MediaType
{
    Audio,
    Video,
    Subs
}

public unsafe class StreamBase : Wrapper<AVStream>
{
    public int Id => Pointer->id;
    public long Duration => (long)(Pointer->duration * TimebaseD);
    public long Frames => Pointer->nb_frames;

    public long StartTime => Pointer->start_time;
    public long StartTimeD => (long)(Pointer->start_time * TimebaseD);
    public AVRational Timebase => Pointer->time_base;
    public double TimebaseD => ffmpeg.av_q2d(Pointer->time_base) * 10000.0 * 1000.0;

    public int Index => Pointer->index;
    public int PtsWrapBits => Pointer->pts_wrap_bits;

    // == CodecParams ==
    public AVCodecParameters* CodecPair => Pointer->codecpar;
    public long BitRate => CodecPair->bit_rate;
    public int BitsPerCodedSample => CodecPair->bits_per_coded_sample;
    public int BitsPerRawSample => CodecPair->bits_per_raw_sample;

    public byte* ExtraData => CodecPair->extradata;
    public int ExtraDataSize => CodecPair->extradata_size;

    public AVCodecID CodecId => CodecPair->codec_id;
    public AVMediaType CodecType => CodecPair->codec_type; // hide (except unknown/generic)?
    public uint CodecTag => CodecPair->codec_tag; // ??

    public StreamBase(AVStream* pointer) : base(pointer)
    {
    }

    protected override void OnDisposing()
    {
        ffmpeg.av_free(Pointer);
    }

    public static implicit operator AVStream*(StreamBase stream) => stream.Pointer;

    public static implicit operator AVCodecParameters*(StreamBase stream) => stream.CodecPair;
}