using NtStreamer.Codec.MediaFrame;
using NtStreamer.Codec.Configuration;

namespace NtStreamer.Codec.MediaEncoder;

public abstract class EncoderBase<TInFrame, TOutFrame> : IDisposable
{
    public abstract bool Open<T>(T option) where T : VideoEncoderConfig;
    public abstract bool PushFrame(ref TInFrame frame);
    public abstract TOutFrame PopPacket();
    public abstract void Dispose();
}

public abstract class VideoEncoderBase : EncoderBase<SafeAvFrame, SafeAvPacket> { }