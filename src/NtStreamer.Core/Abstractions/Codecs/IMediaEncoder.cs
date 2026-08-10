using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public abstract record EncoderConfig;
public record VideoEncoderConfig(int Width, int Height, double Fps) : EncoderConfig;
public record AudioEncoderConfig(int SampleRate, int Channels) : EncoderConfig;

public interface IMediaEncoder : IDisposable
{
    EncoderConfig EncoderConfig {get;}
    CodecType CodecType { get; }
    PooledMediaPacket? EncodeFrame(ReadOnlySpan<byte> yuv420, long pts);
    void Flush();
    void Reset();
}
