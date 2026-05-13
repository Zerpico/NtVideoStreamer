using FFmpeg.AutoGen;

namespace NtStreamer.Codec.MediaStream;

public unsafe class AudioStream : StreamBase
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