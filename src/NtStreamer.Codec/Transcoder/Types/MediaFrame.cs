using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Transcoder.Types;

/// <summary> Managed wrapper around an <see cref="AVFrame"/>. </summary>
public unsafe class MediaFrame : UnsafeWrapper<AVFrame>
{
    public MediaFrame(AVFrame* pointer)
        : base(pointer)
    {
    }

    /// <summary> True when the frame carries no data (used as a signalling / drain frame). </summary>
    public bool IsFlush => IsDisposed
        || Pointer->data.Length == 0
        || (Pointer->data[0] == null && Pointer->data[1] == null && Pointer->data[2] == null && Pointer->data[3] == null);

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

    public AVSampleFormat SampleFormat => IsDisposed ? AVSampleFormat.AV_SAMPLE_FMT_NONE : (AVSampleFormat)Pointer->format;

    public static implicit operator AVFrame*(MediaFrame frame) => frame.Pointer;

    /// <summary> Allocates an empty frame used to receive decoder/filter output. </summary>
    public static MediaFrame CreateFlushFrame() => new(ffmpeg.av_frame_alloc());

    /// <summary> Allocates a frame with a backing buffer of the given geometry. </summary>
    public static MediaFrame CreateFrame(int width, int height, AVPixelFormat format)
    {
        var frame = ffmpeg.av_frame_alloc();
        frame->width = width;
        frame->height = height;
        frame->format = (int)format;

        var ret = ffmpeg.av_frame_get_buffer(frame, 2);
        if (ret != 0)
        {
            ffmpeg.av_frame_free(&frame);
            ret.ThrowIfError("Failed to allocate a new frame");
        }

        return new MediaFrame(frame);
    }

    /// <summary> Unreferences the underlying buffers without freeing the frame struct. </summary>
    public void Wipe() => ffmpeg.av_frame_unref(Pointer);

    protected override void OnDisposing()
    {
        var ptr = Pointer;
        if (ptr == null)
            return;

        ffmpeg.av_frame_free(&ptr);
        UpdatePointer(ptr);
    }
}
