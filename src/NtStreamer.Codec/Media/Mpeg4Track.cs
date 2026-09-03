using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class Mpeg4Track : VideoTrack
{
    public override CodecType CodecType => CodecType.MPEG4;
    public override string SdpCodecName => "MP4V-ES";
    public override bool IsConfigReady => Width > 0 && Height > 0;

    public Mpeg4Track()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (IsConfigReady)
            return false;

        if (!Mpeg4VolParser.TryParseDimensions(accessUnit.Span, out int width, out int height))
            return false;

        if (width > 0 && height > 0)
        {
            Width = width;
            Height = height;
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
