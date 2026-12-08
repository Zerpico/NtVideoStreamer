using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Core.Abstractions.Codecs;

/// <summary> Общее для видео- и аудиоэнкодера </summary>
public interface IMediaEncoder : IDisposable
{
    CodecType CodecType { get; }

    /// <summary> Extradata кодека (SPS/PPS, AudioSpecificConfig), либо пусто </summary>
    byte[] GetExtradata();

    /// <summary> Дописать всё, что осталось в энкодере </summary>
    IReadOnlyList<PooledMediaPacket> Flush();
    void Reset();
}

public interface IVideoEncoder : IMediaEncoder
{
    int Width { get; }
    int Height { get; }
    double Fps { get; }

    /// <summary>
    /// Кодировать сырой кадр в любом пиксельном формате и с любым шагом строк.
    /// PTS - <see cref="CapturedFrame.Timestamp"/>. Все готовые пакеты; пусто - энкодер забуферил вход или пропустил кадр
    /// </summary>
    /// <exception cref="CaptureModeNotSupportedException">Формат кадра не знаком FFmpeg или кадр неполный</exception>
    IReadOnlyList<PooledMediaPacket> Encode(CapturedFrame frame);
}

public interface IAudioEncoder : IMediaEncoder
{
    int SampleRate { get; }
    int Channels { get; }

    /// <summary>
    /// Кодировать кусок interleaved PCM в его формате, с ресемплингом.
    /// PTS - <see cref="CapturedAudio.Timestamp"/>. Все готовые пакеты (0..N на кусок); пусто - энкодер забуферил вход
    /// </summary>
    /// <exception cref="CaptureModeNotSupportedException">PCM-кодек не поддерживается</exception>
    IReadOnlyList<PooledMediaPacket> Encode(CapturedAudio audio);
}
