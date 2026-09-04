using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Types;

/// <summary> A <see cref="MediaFrame"/> carrying decoded/raw video, with type-safe geometry and pixel-format access. </summary>
internal sealed unsafe class VideoFrame : MediaFrame
{
    public VideoFrame(AVFrame* pointer)
        : base(pointer)
    {
    }

    public int Width => IsDisposed ? 0 : Pointer->width;

    public int Height => IsDisposed ? 0 : Pointer->height;

    public AVPixelFormat PixelFormat
    {
        get => IsDisposed ? AVPixelFormat.AV_PIX_FMT_NONE : (AVPixelFormat)Pointer->format;
        set
        {
            if (!IsDisposed)
                Pointer->format = (int)value;
        }
    }

    /// <summary> The hardware frames pool the frame belongs to, or null for a software frame. </summary>
    public AVBufferRef* HwFramesCtx => IsDisposed ? null : Pointer->hw_frames_ctx;

    /// <summary> True when the frame lives in device (GPU) memory. </summary>
    public bool IsHardware => !IsDisposed && Pointer->hw_frames_ctx != null;

    public AVColorSpace ColorSpace => IsDisposed ? AVColorSpace.AVCOL_SPC_UNSPECIFIED : Pointer->colorspace;

    public AVColorRange ColorRange => IsDisposed ? AVColorRange.AVCOL_RANGE_UNSPECIFIED : Pointer->color_range;

    /// <summary> Allocates an empty video frame used to receive decoder/scaler output. </summary>
    public static VideoFrame CreateEmpty() => new(ffmpeg.av_frame_alloc());

    /// <summary> Allocates a video frame with a backing buffer of the given geometry. </summary>
    public static VideoFrame CreateFrame(int width, int height, AVPixelFormat format)
    {
        var frame = ffmpeg.av_frame_alloc();
        frame->width = width;
        frame->height = height;
        frame->format = (int)format;

        var ret = ffmpeg.av_frame_get_buffer(frame, 2);
        if (ret != 0)
        {
            ffmpeg.av_frame_free(&frame);
            ret.ThrowIfError("Failed to allocate a video frame");
        }

        return new VideoFrame(frame);
    }
}
