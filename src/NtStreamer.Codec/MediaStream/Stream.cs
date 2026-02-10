using FFmpeg.AutoGen;
using NtStreamer.Codec.Common;

namespace NtStreamer.Codec.MediaStream;

public unsafe class Stream : Wrapper<AVStream>
{
    public int Id => Pointer->id;
    public long Duration => Pointer->duration;
    public long Frames => Pointer->nb_frames;
    public long StartTime => Pointer->start_time;
    public AVRational Timebase => Pointer->time_base;

    public int Index => Pointer->index;
    public int PtsWrapBits => Pointer->pts_wrap_bits;

    // == CodecParams ==
    public AVCodecParameters* CodecPair => Pointer->codecpar;
    public long BitRate => CodecPair->bit_rate;
    public int BitsPerCodedSample => CodecPair->bits_per_coded_sample;
    public int BitsPerRawSample => CodecPair->bits_per_raw_sample;

    public byte* ExtraData => CodecPair->extradata;
    public int ExtraDataSize => CodecPair->extradata_size;

    //public CodecDescriptor? CodecDescriptor => FindCodecDescriptor(CodecId); // CodecId might change/update from decoders
    public AVCodecID CodecId => CodecPair->codec_id;
    public AVMediaType CodecType => CodecPair->codec_type; // hide (except unknown/generic)?
    public uint CodecTag => CodecPair->codec_tag; // ??
   // public CodecParserView? CodecParser { get { var parser = av_stream_get_parser(_ptr); return parser == null ? null : new(parser); } }

    public Stream(AVStream* pointer) : base(pointer)
    {
    }

    protected override void OnDisposing()
    {
        ffmpeg.av_free(Pointer);
    }

    public static implicit operator AVStream*(Stream stream) => stream.Pointer;

    public static implicit operator AVCodecParameters*(Stream stream) => stream.CodecPair;
}