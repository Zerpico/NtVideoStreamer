using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Types;

/// <summary>
/// Managed-обёртка над AVBufferRef (обычно device- или hw_frames-контекст). Держит одну
/// ссылку, которая релизится на Dispose, если не был вызван SetNonDispose
/// </summary>
internal sealed unsafe class BufferRefWrapper : UnsafeWrapper<AVBufferRef>
{
    private bool _needDispose = true;

    public BufferRefWrapper(AVBufferRef* pointer)
        : base(pointer)
    {
    }

    public static implicit operator AVBufferRef*(BufferRefWrapper wrapper) => wrapper.Pointer;

    /// <summary>Помечает ссылку как внешнюю - не релизить на Dispose</summary>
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
