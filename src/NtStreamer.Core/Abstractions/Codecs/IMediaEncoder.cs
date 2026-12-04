using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public abstract record EncoderConfig;
public record VideoEncoderConfig(int Width, int Height, double Fps) : EncoderConfig;
public record AudioEncoderConfig(SampleRate SampleRate, int Channels, int SampleFormat) : EncoderConfig;

public interface IMediaEncoder : IDisposable
{
    /// <summary> Параметры кодирования </summary>
    EncoderConfig EncoderConfig { get; }

    CodecType CodecType { get; }

    /// <summary>
    /// Кодировать один raw-кадр. <paramref name="ptsTicks"/> - PTS в тиках TimeSpan. Формат
    /// <paramref name="rawFrame"/> - по <see cref="EncoderConfig"/> (видео: planar YUV420P;
    /// аудио: сэмплы в формате энкодера). null - энкодер забуферил вход
    /// </summary>
    PooledMediaPacket? EncodeFrame(ReadOnlySpan<byte> rawFrame, long ptsTicks);

    void Flush();
    void Reset();
}
