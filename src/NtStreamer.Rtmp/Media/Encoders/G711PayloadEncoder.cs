using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>G.711 A-law/µ-law в классическом FLV: SoundFormat 7/8, 8 кГц, моно.</summary>
internal sealed class G711PayloadEncoder : RtmpAudioEncoder
{
    private const byte G711ASoundFormat = 7;
    private const byte G711USoundFormat = 8;

    private readonly byte _soundFormat;

    public G711PayloadEncoder(PcmTrack track) : base(track)
    {
        _soundFormat = track.CodecType == CodecType.PCM_ALAW ? G711ASoundFormat : G711USoundFormat;
    }

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, RtmpPayloadEmit emit)
    {
        if (packet.CodecType is not (CodecType.PCM_ALAW or CodecType.PCM_MULAW))
            return false;

        var data = packet.Data;
        var total = 1 + data.Length;
        if (total > MaxPayloadSize)
            return false;

        EmitPooled(RtmpMessageType.Audio, AudioChunkStreamId, timestamp, total, data, (span, source) =>
        {
            span[0] = (byte)((_soundFormat << 4) | (1 << 1));
            source.CopyTo(span[1..]);
        }, emit);

        return true;
    }
}
