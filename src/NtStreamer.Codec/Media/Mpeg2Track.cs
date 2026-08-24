using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class Mpeg2Track : VideoTrack
{
    public override CodecType CodecType => CodecType.MPEG2VIDEO;
    public override string SdpCodecName => "MPV";
    public override bool IsConfigReady => Width > 0 && Height > 0;
    public override int? StaticPayloadType => 32;

    private static readonly float[] FrameRateTable =
    {
        0,
        24000.0f / 1001,
        24.0f,
        25.0f,
        30000.0f / 1001,
        30.0f,
        50.0f,
        60000.0f / 1001,
        60.0f
    };

    public Mpeg2Track()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (IsConfigReady)
            return false;

        var span = accessUnit.Span;
        for (int i = 0; i + 7 < span.Length; i++)
        {
            if (span[i] == 0x00 && span[i + 1] == 0x00 && span[i + 2] == 0x01 && span[i + 3] == 0xB3)
            {
                Width = (span[i + 4] << 4) | ((span[i + 5] >> 4) & 0x0F);
                Height = ((span[i + 5] & 0x0F) << 8) | span[i + 6];

                int frameRateCode = span[i + 7] & 0x0F;
                if (frameRateCode > 0 && frameRateCode <= 8)
                    FrameRate = FrameRateTable[frameRateCode];

                if (Width > 0 && Height > 0)
                {
                    RaiseChanged();
                    return true;
                }
            }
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
