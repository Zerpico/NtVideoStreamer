using System.Text;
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
        if (!isKeyFrame || IsConfigReady)
            return false;

        var span = accessUnit.Span;
        if (span.Length < 10)
            return false;

        // Uncompressed data chunk (RFC 6386 §9.1): 3-байтный tag, бит 0 первого байта —
        // key_frame (0 = keyframe). Затем 3-байтный start code 0x9D 0x01 0x2A и 14-битные
        // width/height (little-endian, старшие 2 бита — horizontal/vertical scale).
        if ((span[0] & 0x01) != 0)
            return false; // не keyframe
        if (span[3] != 0x9D || span[4] != 0x01 || span[5] != 0x2A)
            return false; // отсутствует VP8 start code — данные не там, где ожидаем

        int width = ((span[7] << 8) | span[6]) & 0x3FFF;
        int height = ((span[9] << 8) | span[8]) & 0x3FFF;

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
