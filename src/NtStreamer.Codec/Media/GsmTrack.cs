using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// GSM 06.10 full-rate (RFC 3551: static payload type 3, 8 kHz mono). Payload - фиксированные
/// фреймы по 33 байта (20 мс), так что хватает реза на границах фрейма
/// </summary>
public sealed class GsmTrack : AudioTrack
{
    /// <summary> Один фрейм GSM 06.10 full-rate </summary>
    public const int BytesPerFrame = 33;

    /// <summary> 20 мс при RTP-клоке 8 kHz  </summary>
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
