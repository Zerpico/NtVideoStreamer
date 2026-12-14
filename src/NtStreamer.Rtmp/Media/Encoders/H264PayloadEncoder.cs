using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Media.Encoders;

/// <summary>H.264 в классическом FLV: AVCC sequence header + NALU с 4-байтной длиной.</summary>
internal sealed class H264PayloadEncoder : RtmpVideoEncoder
{
    private const byte KeyFrame = 0x17;
    private const byte InterFrame = 0x27;
    private const byte AvcSequenceHeader = 0x00;
    private const byte AvcNalu = 0x01;

    private readonly H264Track _track;

    public H264PayloadEncoder(H264Track track) : base(track) => _track = track;

    protected override bool EncodeCore(PooledMediaPacket packet, uint timestamp, TimeSpan compositionTime,
        RtmpPayloadEmit emit)
    {
        if (packet.CodecType != CodecType.H264)
            return false;

        var sps = _track.Sps;
        var pps = _track.Pps;
        if (sps is null || pps is null || sps.Length < 4)
            return false;

        if (ShouldSendConfig())
        {
            var record = RtmpCodecConfig.BuildAvcc(_track);
            var header = new byte[5 + record.Length];
            header[0] = KeyFrame;
            header[1] = AvcSequenceHeader;
            record.CopyTo(header, 5);
            emit(RtmpMessageType.Video, VideoChunkStreamId, timestamp, header);
        }

        var nalus = NalUnitReader.ExtractNalus(packet.DataMemory);
        if (nalus.Count == 0)
            return false;

        var total = 5 + nalus.Sum(nalu => 4 + nalu.Length);
        if (total > MaxPayloadSize)
        {
            WaitForNextKeyframe();
            return false;
        }

        EmitPooled(RtmpMessageType.Video, VideoChunkStreamId, timestamp, total, ReadOnlySpan<byte>.Empty, (span, _) =>
        {
            span[0] = packet.IsKeyPacket ? KeyFrame : InterFrame;
            span[1] = AvcNalu;
            WriteCompositionTime(span[2..5], compositionTime);

            var position = 5;
            foreach (var nalu in nalus)
            {
                WriteLengthPrefixed(span, ref position, nalu.Span);
            }
        }, emit);

        return true;
    }
}
