using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class Vp9Track : VideoTrack
{
    public override CodecType CodecType => CodecType.VP9;
    public override string SdpCodecName => "VP9";
    public override bool IsConfigReady => Width > 0 && Height > 0 && FrameRate > 0;

    /// <summary>VP9 profile (0..3), извлекается из keyframe. Идёт в fmtp profile-id.</summary>
    public int Profile { get; private set; }

    public Vp9Track()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (IsConfigReady)
            return false;

        var span = accessUnit.Span;

        // Полагаемся на frame_sync_code внутри uncompressed header, а не на внешний флаг:
        // разбор идёт битово, т.к. смещения полей размера зависят от profile/color_space.
        if (!Vp9FrameParser.TryParseKeyFrameDimensions(span, out int width, out int height, out int profile))
            return false;

        if (width > 0 && height > 0)
        {
            Width = width;
            Height = height;
            Profile = profile;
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
        // profile-id по RFC (draft-ietf-payload-vp9); помогает строгим клиентам (VLC) распознать поток.
        sb.Append("a=fmtp:").Append(rtpPayloadType).Append(" profile-id=").Append(Profile).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
