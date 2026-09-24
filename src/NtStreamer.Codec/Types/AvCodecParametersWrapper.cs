using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Types;

/// <summary>Managed-обёртка над AVCodecParameters (несёт extradata энкодера).</summary>
internal sealed unsafe class AvCodecParametersWrapper : UnsafeWrapper<AVCodecParameters>
{
    public AvCodecParametersWrapper(AVCodecParameters* pointer)
        : base(pointer)
    {
    }

    public AVRational AspectRatio => IsDisposed ? default : Pointer->sample_aspect_ratio;

    public AVRational FrameRate => IsDisposed ? default : Pointer->framerate;

    /// <summary>Managed-копия extradata (SPS/PPS и т.п.); пустой массив, если её нет.</summary>
    public byte[] GetExtradata()
    {
        if (IsDisposed || Pointer->extradata == null || Pointer->extradata_size <= 0)
            return [];

        var result = new byte[Pointer->extradata_size];
        Marshal.Copy((nint)Pointer->extradata, result, 0, result.Length);
        return result;
    }

    protected override void OnDisposing()
    {
        var ptr = Pointer;
        if (ptr == null)
            return;

        ffmpeg.avcodec_parameters_free(&ptr);
        UpdatePointer(ptr);
    }
}
