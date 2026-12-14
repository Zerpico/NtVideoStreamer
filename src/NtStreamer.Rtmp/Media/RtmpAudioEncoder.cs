using NtStreamer.Core.Models;

namespace NtStreamer.Rtmp.Media;

/// <summary>Базовый упаковщик аудио: один пакет - одно сообщение, без keyframe-логики.</summary>
public abstract class RtmpAudioEncoder : RtmpTrackEncoder
{
    protected const uint AudioChunkStreamId = 4;

    protected RtmpAudioEncoder(AudioTrack track) : base(track)
    {
    }

    public sealed override MediaType MediaType => MediaType.Audio;

    public sealed override bool Encode(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit) => EncodeCore(packet, timestamp, emit);

    protected abstract bool EncodeCore(PooledMediaPacket packet, uint timestamp, RtmpPayloadEmit emit);
}
