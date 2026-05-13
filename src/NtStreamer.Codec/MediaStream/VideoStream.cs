using FFmpeg.AutoGen;

namespace NtStreamer.Codec.MediaStream;

public unsafe class VideoStream : StreamBase
{
    private readonly AVFormatContext* _formatContext;
    public AVRational AvgFrameRate => Pointer->avg_frame_rate;
    public AVRational FrameRate => CodecPair->framerate;
    public double FrameRateD => ffmpeg.av_q2d(Pointer->r_frame_rate);
    public AVRational RealFrameRate => Pointer->r_frame_rate;
    public AVRational GuessedFrameRate => ffmpeg.av_guess_frame_rate(null, Pointer, null); // both format and frame are unused!

    public int Width => CodecPair->width;
    public int Height => CodecPair->height;
    public AVPixelFormat PixelFormat => (AVPixelFormat)CodecPair->format;

    public double FPS => GetFps();
    public double FrameDuration => FPS > 0 ? (long)(10000000 / FPS) : 0;

    private double GetFps()
    {
        var fps = ffmpeg.av_q2d(ffmpeg.av_guess_frame_rate(_formatContext, this, null));
        if (fps == 0)
            fps = 25;
        return fps;
    }

    public VideoStream(AVStream* pointer, AVFormatContext* formatContext) : base(pointer)
    {
        _formatContext = formatContext;
    }
}