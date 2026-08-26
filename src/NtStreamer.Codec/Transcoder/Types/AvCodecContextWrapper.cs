using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Transcoder.Types;

/// <summary> Managed wrapper around an <see cref="AVCodecContext"/>. </summary>
public sealed unsafe class AvCodecContextWrapper : UnsafeWrapper<AVCodecContext>
{
    public AvCodecContextWrapper(AVCodecContext* pointer)
        : base(pointer)
    {
    }

    public static implicit operator AVCodecContext*(AvCodecContextWrapper wrapper) => wrapper.Pointer;

    public int Width => Pointer->width;

    public int Height => Pointer->height;

    public AVPixelFormat PixelFormat => Pointer->pix_fmt;

    public AVRational TimeBase => Pointer->time_base;

    public AVRational AspectRatio => Pointer->sample_aspect_ratio;

    /// <summary> The hardware pixel format taken from the bound frames context, or NONE for software. </summary>
    public AVPixelFormat HwPixelFormat
    {
        get
        {
            if (Pointer->hw_frames_ctx == null)
                return AVPixelFormat.AV_PIX_FMT_NONE;

            var framesCtx = (AVHWFramesContext*)Pointer->hw_frames_ctx->data;
            return framesCtx->format;
        }
    }

    protected override void OnDisposing()
    {
        var ptr = Pointer;
        if (ptr == null)
            return;

        ffmpeg.avcodec_free_context(&ptr);
        UpdatePointer(ptr);
    }
}
