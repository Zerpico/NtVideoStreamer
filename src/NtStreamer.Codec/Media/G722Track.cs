using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// G.722 wideband telephony audio (RFC 3551: static payload type 9). The codec runs at 16 kHz but its
/// RTP timestamp clock is 8 kHz, so <see cref="MediaTrack.TimebaseDen"/> must be 8000 — the splitter
/// advances timestamps in 8 kHz units (160 per 20 ms). Payload has no framing header, so RTP delivery
/// only needs frame-aligned splitting (<see cref="BytesPerFrame"/>).
/// </summary>
public sealed class G722Track : AudioTrack
{
    /// <summary> RTP clock rate per RFC 3551 — half of the actual 16 kHz sample rate. </summary>
    public const int RtpClockRate = 8000;

    /// <summary> 20 ms of G.722 at 64 kbit/s. </summary>
    public const int BytesPerFrame = 160;

    /// <summary> 20 ms of audio expressed in RTP clock units (8 kHz). </summary>
    public const int SamplesPerFrame = 160;

    public override CodecType CodecType => CodecType.ADPCM_G722;
    public override string SdpCodecName => "G722";
    public override bool IsConfigReady => true;
    public override int? StaticPayloadType => 9;

    public G722Track()
    {
        SampleRate = 16000;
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
        // RFC 3551 fixes the clock at 8000 for G722; channel count is implicitly mono and omitted.
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(RtpClockRate.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
