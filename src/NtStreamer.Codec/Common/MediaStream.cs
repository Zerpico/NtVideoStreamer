using FFmpeg.AutoGen;
using NtStreamer.Codec.Format;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NtStreamer.Codec.Common;

public unsafe class MediaStream : Wrapper<AVStream>
{
    public int Id => Pointer->id;
    public long Duration => Pointer->duration;
    public long Frames => Pointer->nb_frames;
    public long StartTime => Pointer->start_time;
    public AVRational Timebase => Pointer->time_base;

    public int Index => Pointer->index;
    public int PtsWrapBits => Pointer->pts_wrap_bits;

    // == CodecParams ==
    protected AVCodecParameters* CodecPair => Pointer->codecpar;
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

    public MediaStream(AVStream* pointer) : base(pointer)
    {
    }

    protected override void OnDisposing()
    {
        ffmpeg.av_free(Pointer);
    }

    public static implicit operator AVStream*(MediaStream stream) => stream.Pointer;

    public static implicit operator AVCodecParameters*(MediaStream stream) => stream.CodecPair;
}

public unsafe class VideoStream : MediaStream
{
    public AVRational AvgFrameRate => Pointer->avg_frame_rate;
    public AVRational FrameRate => CodecPair->framerate;
    public double FrameRateD => ffmpeg.av_q2d(Pointer->r_frame_rate);
    public AVRational RealFrameRate => Pointer->r_frame_rate;
    public AVRational GuessedFrameRate => ffmpeg.av_guess_frame_rate(null, Pointer, null); // both format and frame are unused!

    public int Width => CodecPair->width;
    public int Height  => CodecPair->height;

    public VideoStream(AVStream* pointer) : base(pointer)
    {
    }
}

public unsafe class AudioStream : MediaStream
{
    public int BlockAlign => CodecPair->block_align;
    public AVChannelLayout ChannelLayout => CodecPair->ch_layout;
    public int FrameSize => CodecPair->frame_size;
    public int InitPad => CodecPair->initial_padding;
    public AVSampleFormat SampleFormat => (AVSampleFormat)CodecPair->format;
    public int SampleRate => CodecPair->sample_rate;
    public int SeekPreRoll => CodecPair->seek_preroll;
    //public int                  TrailPad            => _codecpar->trailing_padding; // Unused

    // helpers
    public int Channels => CodecPair->ch_layout.nb_channels;
    public AudioStream(AVStream* pointer) : base(pointer)
    {
    }
}