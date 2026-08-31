using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Types;

/// <summary>
/// Managed wrapper around an <see cref="AVFrame"/>. Concrete base type carrying data common to every media kind;
/// <see cref="VideoFrame"/> and <see cref="AudioFrame"/> add media-specific, type-safe accessors. Kept concrete so
/// future frame kinds (subtitles, data) can be represented without a dedicated subclass.
/// </summary>
internal unsafe class MediaFrame : UnsafeWrapper<AVFrame>
{
    public MediaFrame(AVFrame* pointer)
        : base(pointer)
    {
    }

    /// <summary> True when the frame carries no data (used as a signalling / drain frame). </summary>
    public bool IsFlush => IsDisposed
        || Pointer->data.Length == 0
        || (Pointer->data[0] == null && Pointer->data[1] == null && Pointer->data[2] == null && Pointer->data[3] == null);

    /// <summary> Presentation timestamp in the frame's own units. </summary>
    public long Pts
    {
        get => IsDisposed ? ffmpeg.AV_NOPTS_VALUE : Pointer->pts;
        set
        {
            if (!IsDisposed)
                Pointer->pts = value;
        }
    }

    /// <summary> Best-effort presentation timestamp computed by the decoder. </summary>
    public long BestEffortTimestamp => IsDisposed ? ffmpeg.AV_NOPTS_VALUE : Pointer->best_effort_timestamp;

    /// <summary> Frame duration in the frame's own units (0 when unknown). </summary>
    public long Duration
    {
        get => IsDisposed ? 0 : Pointer->duration;
        set
        {
            if (!IsDisposed)
                Pointer->duration = value;
        }
    }

    public static implicit operator AVFrame*(MediaFrame frame) => frame.Pointer;

    /// <summary> Allocates an empty frame used to receive decoder/filter output. </summary>
    public static MediaFrame CreateFlushFrame() => new(ffmpeg.av_frame_alloc());

    /// <summary> Copies frame metadata (timestamps, colorimetry, etc.) from <paramref name="source"/>. </summary>
    public void CopyPropsFrom(MediaFrame source) => ffmpeg.av_frame_copy_props(Pointer, source.Pointer);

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
