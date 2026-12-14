using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>VP9 в Enhanced RTMP: fourcc `vp09`, конфиг-запись и сырые кадры без cts.</summary>
internal sealed class Vp9PayloadEncoder : RtmpVideoEncoder
{
    private const byte ExVideoHeader = 0x80;
    private const byte SequenceStart = 0;
    private const byte CodedFrames = 1;
    private const byte KeyFrameType = 1;
    private const byte InterFrameType = 2;

    private readonly Vp9Track _track;

    public Vp9PayloadEncoder(Vp9Track track) : base(track) => _track = track;

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit)
    {
        if (packet.CodecType != CodecType.VP9 || !_track.IsConfigReady)
            return false;

        if (ShouldSendConfig())
        {
            var record = RtmpCodecConfig.BuildVp9(_track);
            var header = new byte[5 + record.Length];
            header[0] = (byte)(ExVideoHeader | (KeyFrameType << 4) | SequenceStart);
            "vp09"u8.CopyTo(header.AsSpan(1));
            record.CopyTo(header, 5);
            emit(RtmpMessageType.Video, VideoChunkStreamId, timestamp, header);
        }

        var data = packet.Data;
        var total = 1 + 4 + data.Length;
        if (total > MaxPayloadSize)
        {
            WaitForNextKeyframe();
            return false;
        }

        EmitPooled(RtmpMessageType.Video, VideoChunkStreamId, timestamp, total, data, (span, source) =>
        {
            var frameType = packet.IsKeyPacket ? KeyFrameType : InterFrameType;
            span[0] = (byte)(ExVideoHeader | (frameType << 4) | CodedFrames);
            "vp09"u8.CopyTo(span[1..5]);
            source.CopyTo(span[5..]);
        }, emit);

        return true;
    }
}
