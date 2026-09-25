using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Types;

/// <summary>Managed-обёртка над AVCodecContext</summary>
internal sealed unsafe class AvCodecContextWrapper : UnsafeWrapper<AVCodecContext>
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

    /// <summary> Из привязанного hw_frames_ctx; NONE для software </summary>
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
