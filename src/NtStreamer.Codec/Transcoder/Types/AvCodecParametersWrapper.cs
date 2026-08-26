using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;
using System.Runtime.InteropServices;

namespace NtStreamer.Codec.Transcoder.Types;

/// <summary> Managed wrapper around <see cref="AVCodecParameters"/> (used to carry encoder extradata). </summary>
public sealed unsafe class AvCodecParametersWrapper : UnsafeWrapper<AVCodecParameters>
{
    public AvCodecParametersWrapper(AVCodecParameters* pointer)
        : base(pointer)
    {
    }

    public AVRational AspectRatio => IsDisposed ? default : Pointer->sample_aspect_ratio;

    public AVRational FrameRate => IsDisposed ? default : Pointer->framerate;

    /// <summary> Returns a managed copy of the codec extradata (SPS/PPS/etc), or empty when there is none. </summary>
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
