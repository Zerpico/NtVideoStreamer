using NtStreamer.Core.Models;

namespace NtStreamer.Rtmp.Media;

/// <summary>
/// Базовый упаковщик видео: не отправляет кадры до keyframe и после любого пропуска
/// снова ждёт keyframe (проектное правило).
/// </summary>
public abstract class RtmpVideoEncoder : RtmpTrackEncoder
{
    protected const uint VideoChunkStreamId = 5;
    private const int MaxCompositionTime = 8_388_607;
    private const int MinCompositionTime = -8_388_608;

    private bool _waitingKeyframe = true;

    protected RtmpVideoEncoder(MediaTrack track) : base(track)
    {
    }

    public sealed override MediaType MediaType => MediaType.Video;

    public sealed override bool Encode(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit)
    {
        if (_waitingKeyframe && !packet.IsKeyPacket)
            return false;

        var encoded = EncodeCore(packet, timestamp, compositionTime, emit);
        if (encoded)
            _waitingKeyframe = false;
        return encoded;
    }

    protected abstract bool EncodeCore(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit);

    protected void WaitForNextKeyframe() => _waitingKeyframe = true;

    protected static void WriteLengthPrefixed(Span<byte> destination, ref int position, ReadOnlySpan<byte> nalu)
    {
        var length = nalu.Length;
        destination[position++] = (byte)(length >> 24);
        destination[position++] = (byte)(length >> 16);
        destination[position++] = (byte)(length >> 8);
        destination[position++] = (byte)length;
        nalu.CopyTo(destination[position..]);
        position += length;
    }

    protected static void WriteCompositionTime(Span<byte> destination, TimeSpan compositionTime)
    {
        var value = (long)compositionTime.TotalMilliseconds;
        value = Math.Clamp(value, MinCompositionTime, MaxCompositionTime);
        var raw = (uint)value & 0xFFFFFF;
        destination[0] = (byte)(raw >> 16);
        destination[1] = (byte)(raw >> 8);
        destination[2] = (byte)raw;
    }
}
