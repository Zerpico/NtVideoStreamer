using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Common;

internal unsafe class AvbsfWrapper : Wrapper<AVBSFContext>
{
    public AvbsfWrapper(AVBSFContext* pointer) : base(pointer)
    {
    }

    protected override void OnDisposing()
    {
        if (Pointer != null)
        {
            var ptr = Pointer;
            ffmpeg.av_bsf_free(&ptr);
        }
    }
}