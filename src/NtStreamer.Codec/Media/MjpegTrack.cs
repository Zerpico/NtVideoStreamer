using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class MjpegTrack : VideoTrack
{
    public override CodecType CodecType => CodecType.MJPEG;
    public override string SdpCodecName => "JPEG";
    public override int? StaticPayloadType => 26;
    public override bool IsConfigReady => true;

    public MjpegTrack()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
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
