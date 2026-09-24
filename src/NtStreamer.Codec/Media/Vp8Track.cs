using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class Vp8Track : VideoTrack
{
    public override CodecType CodecType => CodecType.VP8;
    public override string SdpCodecName => "VP8";
    public override bool IsConfigReady => Width > 0 && Height > 0;

    public Vp8Track()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (IsConfigReady)
            return false;

        // Достоверность keyframe и разбор размеров - по битстриму (не по внешнему флагу).
        if (!Vp8FrameParser.TryParseKeyFrameDimensions(accessUnit.Span, out int width, out int height))
            return false;

        Width = width;
        Height = height;
        RaiseChanged();
        return true;
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=video 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(TimebaseDen).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
