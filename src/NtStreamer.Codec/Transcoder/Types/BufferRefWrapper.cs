using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Transcoder.Types;

/// <summary>
/// Managed wrapper around an <see cref="AVBufferRef"/> (typically a hardware device context or a
/// hardware frames context). Owns a single reference which is released on dispose unless
/// <see cref="SetNonDispose"/> was called.
/// </summary>
public sealed unsafe class BufferRefWrapper : UnsafeWrapper<AVBufferRef>
{
    private bool _needDispose = true;

    public BufferRefWrapper(AVBufferRef* pointer)
        : base(pointer)
    {
    }

    public static implicit operator AVBufferRef*(BufferRefWrapper wrapper) => wrapper.Pointer;

    /// <summary> Marks the reference as externally owned so it will not be released on dispose. </summary>
    public void SetNonDispose() => _needDispose = false;

    protected override void OnDisposing()
    {
        if (!_needDispose)
            return;

        var ptr = Pointer;
        if (ptr == null)
            return;

        ffmpeg.av_buffer_unref(&ptr);
        UpdatePointer(ptr);
    }
}
