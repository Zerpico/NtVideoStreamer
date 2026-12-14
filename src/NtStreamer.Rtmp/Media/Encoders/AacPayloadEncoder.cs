using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>AAC в классическом FLV: AudioSpecificConfig и raw AAC без ADTS.</summary>
internal sealed class AacPayloadEncoder : RtmpAudioEncoder
{
    private const byte AacSoundFormat = 10;

    private readonly AACTrack _track;

    public AacPayloadEncoder(AACTrack track) : base(track) => _track = track;

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, RtmpPayloadEmit emit)
    {
        if (packet.CodecType != CodecType.AAC)
            return false;

        var config = _track.AudioSpecificConfig;
        if (config is null)
            return false;

        var flags = AudioFlags(_track);

        if (ShouldSendConfig())
        {
            var header = new byte[2 + config.Length];
            header[0] = flags;
            header[1] = 0x00;
            config.CopyTo(header, 2);
            emit(RtmpMessageType.Audio, AudioChunkStreamId, timestamp, header);
        }

        var data = StripAdts(packet.Data);
        var total = 2 + data.Length;
        if (total > MaxPayloadSize)
            return false;

        EmitPooled(RtmpMessageType.Audio, AudioChunkStreamId, timestamp, total, data, (span, source) =>
        {
            span[0] = flags;
            span[1] = 0x01;
            source.CopyTo(span[2..]);
        }, emit);

        return true;
    }

    private static byte AudioFlags(AACTrack track) =>
        (byte)((AacSoundFormat << 4) | (3 << 2) | (1 << 1) | (track.Channels > 1 ? 1 : 0));

    private static ReadOnlySpan<byte> StripAdts(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 7 && data[0] == 0xFF && (data[1] & 0xF6) == 0xF0)
        {
            var headerSize = (data[1] & 0x01) == 0 ? 9 : 7;
            if (data.Length > headerSize)
                return data[headerSize..];
        }

        return data;
    }
}
