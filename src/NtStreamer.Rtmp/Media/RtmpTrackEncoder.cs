using System.Buffers;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;

namespace NtStreamer.Rtmp.Media;

/// <summary>
/// Упаковщик одного трека в тела RTMP-сообщений. Аналог <c>RtpPacketizer</c>:
/// подклассы знают кодек, базовый класс - общие правила (конфиг, буферы).
/// </summary>
public abstract class RtmpTrackEncoder
{
    protected const int MaxPayloadSize = 0xFFFFFF;

    protected delegate void PayloadWriter(Span<byte> destination, ReadOnlySpan<byte> source);

    private int _configVersion = -1;

    protected RtmpTrackEncoder(MediaTrack track)
    {
        Track = track;
    }

    public MediaTrack Track { get; }

    public abstract MediaType MediaType { get; }

    public abstract bool Encode(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit);

    /// <summary>true - конфиг трека изменился и sequence header нужно отправить повторно.</summary>
    protected bool ShouldSendConfig()
    {
        if (_configVersion == Track.ConfigVersion)
            return false;

        _configVersion = Track.ConfigVersion;
        return true;
    }

    protected static void EmitPooled(byte messageType, uint chunkStreamId, uint timestamp, int length,
        ReadOnlySpan<byte> source, PayloadWriter write, RtmpPayloadEmit emit)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            var span = buffer.AsSpan(0, length);
            write(span, source);
            emit(messageType, chunkStreamId, timestamp, span);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Фабрика по типу трека; null - кодек не поддерживается RTMP.</summary>
    public static RtmpTrackEncoder? Create(MediaTrack track) => track switch
    {
        H264Track h264 => new Encoders.H264PayloadEncoder(h264),
        H265Track h265 => new Encoders.H265PayloadEncoder(h265),
        Vp9Track vp9 => new Encoders.Vp9PayloadEncoder(vp9),
        AACTrack aac => new Encoders.AacPayloadEncoder(aac),
        OpusTrack opus => new Encoders.OpusPayloadEncoder(opus),
        Mp3Track mp3 => new Encoders.Mp3PayloadEncoder(mp3),
        PcmTrack pcm when pcm.CodecType is CodecType.PCM_ALAW or CodecType.PCM_MULAW =>
            new Encoders.G711PayloadEncoder(pcm),
        _ => null
    };
}
