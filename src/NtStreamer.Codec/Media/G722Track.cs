using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// G.722 (RFC 3551, static payload type 9). Кодек работает на 16 kHz, но RTP-клок 8 kHz,
/// поэтому TimebaseDen = 8000, а таймстемпы идут в 8 kHz-единицах (160 на 20 мс).
/// У payload нет framing-заголовка - хватает реза на границах фрейма
/// </summary>
public sealed class G722Track : AudioTrack
{
    /// <summary> RTP-клок по RFC 3551 - вдвое меньше реальных 16 kHz </summary>
    public const int RtpClockRate = 8000;

    /// <summary> 20 мс G.722 при 64 kbit/s </summary>
    public const int BytesPerFrame = 160;

    /// <summary> 20 мс в RTP-единицах (8 kHz) </summary>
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
