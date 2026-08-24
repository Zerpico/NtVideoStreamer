using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class Vp9Track : VideoTrack
{
    public override CodecType CodecType => CodecType.VP9;
    public override string SdpCodecName => "VP9";
    public override bool IsConfigReady => Width > 0 && Height > 0;

    public Vp9Track()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (!isKeyFrame || IsConfigReady)
            return false;

        var span = accessUnit.Span;
        if (span.Length < 10)
            return false;

        // VP9 keyframe header parsing is more complex than VP8
        // For now, use a simplified approach
        Width = ((span[7] << 8) | span[6]) & 0x3FFF;
        Height = ((span[9] << 8) | span[8]) & 0x3FFF;

        if (Width > 0 && Height > 0)
        {
            RaiseChanged();
            return true;
        }

        return false;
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
