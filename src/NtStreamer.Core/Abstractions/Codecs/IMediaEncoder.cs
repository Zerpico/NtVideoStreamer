using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public abstract record EncoderConfig;
public record VideoEncoderConfig(int Width, int Height, double Fps) : EncoderConfig;
public record AudioEncoderConfig(int SampleRate, int Channels, int SampleFormat) : EncoderConfig;

public interface IMediaEncoder : IDisposable
{
    /// <summary> Describes what the encoder expects on its input (geometry/format), so producers know what to send. </summary>
    EncoderConfig EncoderConfig { get; }

    CodecType CodecType { get; }

    /// <summary>
    /// Encodes one raw frame. <paramref name="ptsTicks"/> is the presentation timestamp in <see cref="TimeSpan"/> ticks.
    /// The layout of <paramref name="rawFrame"/> is dictated by <see cref="EncoderConfig"/> (video: planar YUV420P;
    /// audio: raw samples in the encoder's sample format). Returns a packet, or null when the encoder buffered the input.
    /// </summary>
    PooledMediaPacket? EncodeFrame(ReadOnlySpan<byte> rawFrame, long ptsTicks);

    void Flush();
    void Reset();
}
