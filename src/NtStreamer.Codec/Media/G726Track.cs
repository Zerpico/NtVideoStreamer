using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// G.726 ADPCM telephony audio (RFC 3551). The bit rate is part of the format name (G726-16/24/32/40);
/// only G.726-32 in octet-aligned (big-endian) packing has a static payload type (2). FFmpeg exposes two
/// codec IDs for the two octet packings (<c>adpcm_g726</c> and <c>adpcm_g726le</c>); the little-endian
/// variant is common in camera firmware and always needs a dynamic payload type.
/// </summary>
public sealed class G726Track : AudioTrack
{
    /// <summary> One 20 ms frame per channel in RTP clock units (8 kHz). </summary>
    public const int SamplesPerFrame = 160;

    public bool LittleEndian { get; }

    /// <summary> Bits per coded sample: 2 (16 kbit/s), 3 (24), 4 (32) or 5 (40 kbit/s). </summary>
    public int BitsPerCodedSample { get; }

    public int Bitrate => BitsPerCodedSample * 8000;

    /// <summary> Size of one 20 ms frame (160 samples × bitsPerSample). </summary>
    public int BytesPerFrame => SamplesPerFrame * BitsPerCodedSample / 8;

    public override CodecType CodecType => LittleEndian ? CodecType.ADPCM_G726LE : CodecType.ADPCM_G726;
    public override string SdpCodecName => $"G726-{Bitrate / 1000}";
    public override bool IsConfigReady => true;

    public override int? StaticPayloadType => !LittleEndian && BitsPerCodedSample == 4 ? 2 : null;

    public G726Track(int bitsPerCodedSample, bool littleEndian = false)
    {
        if (bitsPerCodedSample is < 2 or > 5)
            throw new ArgumentOutOfRangeException(nameof(bitsPerCodedSample), "G.726 supports 2..5 bits per sample.");

        BitsPerCodedSample = bitsPerCodedSample;
        LittleEndian = littleEndian;
        SampleRate = 8000;
        Channels = 1;
        BitsPerSample = bitsPerCodedSample;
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
