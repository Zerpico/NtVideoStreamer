using FFmpeg.AutoGen;

namespace NtStreamer.Codec.MediaStream;
public unsafe class VideoStream : Stream
{
    public AVRational AvgFrameRate => Pointer->avg_frame_rate;
    public AVRational FrameRate => CodecPair->framerate;
    public double FrameRateD => ffmpeg.av_q2d(Pointer->r_frame_rate);
    public AVRational RealFrameRate => Pointer->r_frame_rate;
    public AVRational GuessedFrameRate => ffmpeg.av_guess_frame_rate(null, Pointer, null); // both format and frame are unused!

    public int Width => CodecPair->width;
    public int Height => CodecPair->height;

    public VideoStream(AVStream* pointer) : base(pointer)
    {
    }
}