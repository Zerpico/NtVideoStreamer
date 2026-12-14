using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>H.265 в Enhanced RTMP: fourcc `hvc1`, HVCC sequence header, NALU с 4-байтной длиной.</summary>
internal sealed class H265PayloadEncoder : RtmpVideoEncoder
{
    private const byte ExVideoHeader = 0x80;
    private const byte SequenceStart = 0;
    private const byte CodedFrames = 1;
    private const byte KeyFrameType = 1;
    private const byte InterFrameType = 2;

    private readonly H265Track _track;

    public H265PayloadEncoder(H265Track track) : base(track) => _track = track;

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit)
    {
        if (packet.CodecType != CodecType.HEVC)
            return false;

        if (_track.Vps is null || _track.Sps is null || _track.Pps is null || _track.Sps.Length < 14)
            return false;

        if (ShouldSendConfig())
        {
            var record = RtmpCodecConfig.BuildHvcc(_track);
            var header = new byte[5 + record.Length];
            header[0] = (byte)(ExVideoHeader | (KeyFrameType << 4) | SequenceStart);
            "hvc1"u8.CopyTo(header.AsSpan(1));
            record.CopyTo(header, 5);
            emit(RtmpMessageType.Video, VideoChunkStreamId, timestamp, header);
        }

        var nalus = NalUnitReader.ExtractNalus(packet.DataMemory);
        if (nalus.Count == 0)
            return false;

        var total = 1 + 4 + 3 + nalus.Sum(nalu => 4 + nalu.Length);
        if (total > MaxPayloadSize)
        {
            WaitForNextKeyframe();
            return false;
        }

        EmitPooled(RtmpMessageType.Video, VideoChunkStreamId, timestamp, total, ReadOnlySpan<byte>.Empty, (span, _) =>
        {
            var frameType = packet.IsKeyPacket ? KeyFrameType : InterFrameType;
            span[0] = (byte)(ExVideoHeader | (frameType << 4) | CodedFrames);
            "hvc1"u8.CopyTo(span[1..5]);
            WriteCompositionTime(span[5..8], compositionTime);

            var position = 8;
            foreach (var nalu in nalus)
            {
                WriteLengthPrefixed(span, ref position, nalu.Span);
            }
        }, emit);

        return true;
    }
}
