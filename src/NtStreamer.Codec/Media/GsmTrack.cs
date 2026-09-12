using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// GSM 06.10 full-rate telephony audio (RFC 3551: static payload type 3, 8 kHz mono).
/// Payload is a sequence of fixed 33-byte frames (20 ms each), so RTP delivery only needs
/// frame-aligned splitting.
/// </summary>
public sealed class GsmTrack : AudioTrack
{
    /// <summary> One GSM 06.10 full-rate frame. </summary>
    public const int BytesPerFrame = 33;

    /// <summary> 20 ms at the 8 kHz RTP clock. </summary>
    public const int SamplesPerFrame = 160;

    public override CodecType CodecType => CodecType.GSM;
    public override string SdpCodecName => "GSM";
    public override bool IsConfigReady => true;
    public override int? StaticPayloadType => 3;

    public GsmTrack()
    {
        SampleRate = 8000;
        Channels = 1;
        BitsPerSample = 16;
    }

    public void Configure(int sampleRate, int channels)
    {
        SampleRate = sampleRate;
        Channels = channels;
        RaiseChanged();
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=audio 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(SampleRate.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
