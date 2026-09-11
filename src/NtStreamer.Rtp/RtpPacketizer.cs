using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtp.Packetizers;

namespace NtStreamer.Rtp;

/// <summary>
/// Базовый класс RTP-пакетизатора одного трека (по образцу <c>RtpEncoder</c> из
/// simple-media-server). Превращает один access-unit в один или несколько RTP-пакетов
/// согласно payload-формату конкретного кодека и отдаёт их через <see cref="EmitDelegate"/>.
///
/// Идея абстракции:
///   * протокол-адаптеры (RTSP / RTMP / WebRTC) НЕ знают деталей упаковки кодеков —
///     они лишь создают пакетизатор через <see cref="Create"/> и зовут <see cref="Packetize"/>;
///   * каждый конкретный пакетизатор сам знает свой трек (для inband-параметров вроде
///     SPS/PPS/VPS) и сам решает single/fragmented и marker-бит;
///   * добавление нового кодека = новый подкласс + одна ветка в <see cref="Create"/>.
///
/// Пакетизатор создаётся ОДИН на трек на подписчика (per SETUP-сессия), поэтому
/// может хранить per-stream состояние (например «уже отправил parameter sets»).
/// Позиция потока (seq / SSRC / RTP timestamp) живёт в <see cref="RtpStreamState"/>,
/// который передаётся в <see cref="Packetize"/>.
/// </summary>
public abstract class RtpPacketizer
{
    /// <summary>
    /// Делегат отправки одного готового RTP-пакета (заголовок + payload в одном буфере).
    /// Реализация ДОЛЖНА завершить использование <paramref name="rtpPacket"/> до возврата
    /// (синхронно записать в сокет или скопировать).
    /// </summary>
    public delegate void EmitDelegate(ReadOnlySpan<byte> rtpPacket);

    /// <summary>Динамический RTP payload type (обычно 96..127).</summary>
    public byte PayloadType { get; }

    /// <summary>
    /// Максимальный размер RTP-пакета (RTP-заголовок + payload).
    /// Для TCP-interleaved держим консервативные ~1400, чтобы не упереться в MTU.
    /// </summary>
    public int MaxPayloadSize { get; }

    protected RtpPacketizer(byte payloadType, int maxPayloadSize)
    {
        if (maxPayloadSize <= RtpHeader.HeaderSize)
            throw new ArgumentOutOfRangeException(nameof(maxPayloadSize));

        PayloadType = payloadType;
        MaxPayloadSize = maxPayloadSize;
    }

    /// <summary>
    /// Запакетировать один access-unit и для каждого RTP-пакета вызвать <paramref name="emit"/>.
    /// База проверяет пустоту и пересчитывает PTS в RTP timestamp; упаковку делает подкласс.
    /// </summary>
    /// <param name="accessUnit">Полный access-unit (для видео — NALU; для аудио — AU).</param>
    /// <param name="isKeyFrame">Ключевой ли это пакет (для inband-инжекта parameter sets).</param>
    /// <param name="timestamp">PTS пакета в универсальной единице ядра (<see cref="TimeSpan"/>).</param>
    /// <param name="state">Состояние RTP-потока: seq / SSRC / база timestamp.</param>
    /// <param name="emit">Куда отправлять готовые RTP-пакеты.</param>
    public void Packetize(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        TimeSpan timestamp,
        RtpStreamState state,
        EmitDelegate emit)
    {
        if (accessUnit.IsEmpty)
            return;
        uint rtpTimestamp = state.ToRtpTimestamp(timestamp);
        PacketizeCore(accessUnit, isKeyFrame, rtpTimestamp, state, emit);
    }

    /// <summary>Кодек-специфичная упаковка. Вызывается из <see cref="Packetize"/>.</summary>
    protected abstract void PacketizeCore(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        uint rtpTimestamp,
        RtpStreamState state,
        EmitDelegate emit);

    /// <summary>
    /// Фабрика: подобрать пакетизатор по кодеку трека (по образцу
    /// <c>RtpEncoder::create(trackInfo)</c>). Неизвестные кодеки получают
    /// generic-упаковку (один RTP-пакет на access-unit).
    /// </summary>
    public static RtpPacketizer Create(MediaTrack track, byte payloadType, int maxPayloadSize = 1400)
    {
        ArgumentNullException.ThrowIfNull(track);
        return track.CodecType switch
        {
            CodecType.H264 => new H264RtpPacketizer(track, payloadType, maxPayloadSize),
            CodecType.HEVC => new H265RtpPacketizer(track, payloadType, maxPayloadSize),
            CodecType.VVC => new H265RtpPacketizer(track, payloadType, maxPayloadSize),
            CodecType.VP8 => new Vp8RtpPacketizer(payloadType, maxPayloadSize),
            CodecType.VP9 => new Vp9RtpPacketizer(payloadType, maxPayloadSize),
            CodecType.MPEG2VIDEO => new Mpeg2RtpPacketizer(payloadType, maxPayloadSize),
            CodecType.MJPEG => track is MjpegTrack vt ? new MjpegRtpPacketizer(vt, payloadType, maxPayloadSize) : new GenericRtpPacketizer(payloadType, maxPayloadSize),
            CodecType.AAC => new AacRtpPacketizer(payloadType, maxPayloadSize),
            // MPA (RFC 5219) covers all MPEG audio layers, so MP2 shares the MP3 packetizer.
            CodecType.MP3 or CodecType.MP2 => new Mp3RtpPacketizer(payloadType, maxPayloadSize),
            // Header-less frame-aligned telephony audio: split by frames, advance timestamps per frame.
            CodecType.PCM_ALAW or CodecType.PCM_MULAW => new AudioFrameRtpPacketizer(payloadType, 160, 160, maxPayloadSize),
            CodecType.ADPCM_G722 => new AudioFrameRtpPacketizer(payloadType, G722Track.BytesPerFrame, G722Track.SamplesPerFrame, maxPayloadSize),
            CodecType.GSM => new AudioFrameRtpPacketizer(payloadType, GsmTrack.BytesPerFrame, GsmTrack.SamplesPerFrame, maxPayloadSize),
            CodecType.ADPCM_G726 or CodecType.ADPCM_G726LE => track is G726Track g726
                ? new AudioFrameRtpPacketizer(payloadType, g726.BytesPerFrame, G726Track.SamplesPerFrame, maxPayloadSize)
                : new GenericRtpPacketizer(payloadType, maxPayloadSize),
            CodecType.PCM_S16LE or CodecType.PCM_S16BE => track is L16Track l16
                ? new AudioFrameRtpPacketizer(payloadType, l16.BytesPerFrame, L16Track.SamplesPerFrame, maxPayloadSize, swapByteOrder: l16.LittleEndianSource)
                : new GenericRtpPacketizer(payloadType, maxPayloadSize),
            // MPEG-4: generic packetizer (proper RFC 6416 support requires complex implementation)
            _ => new GenericRtpPacketizer(payloadType, maxPayloadSize),
        };
    }
}

