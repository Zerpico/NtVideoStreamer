using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>Opus в Enhanced RTMP: fourcc `Opus`, OpusHead и raw Opus-пакеты.</summary>
internal sealed class OpusPayloadEncoder : RtmpAudioEncoder
{
    private const byte ExAudioHeader = 0x90;
    private const byte SequenceStart = 0;
    private const byte CodedFrames = 1;

    private readonly OpusTrack _track;

    public OpusPayloadEncoder(OpusTrack track) : base(track) => _track = track;

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, RtmpPayloadEmit emit)
    {
        if (packet.CodecType != CodecType.OPUS)
            return false;

        if (ShouldSendConfig())
        {
            var head = RtmpCodecConfig.BuildOpusHead(_track);
            var header = new byte[5 + head.Length];
            header[0] = (byte)(ExAudioHeader | SequenceStart);
            "Opus"u8.CopyTo(header.AsSpan(1));
            head.CopyTo(header, 5);
            emit(RtmpMessageType.Audio, AudioChunkStreamId, timestamp, header);
        }

        var data = packet.Data;
        var total = 5 + data.Length;
        if (total > MaxPayloadSize)
            return false;

        EmitPooled(RtmpMessageType.Audio, AudioChunkStreamId, timestamp, total, data, (span, source) =>
        {
            span[0] = (byte)(ExAudioHeader | CodedFrames);
            "Opus"u8.CopyTo(span[1..5]);
            source.CopyTo(span[5..]);
        }, emit);

        return true;
    }
}
