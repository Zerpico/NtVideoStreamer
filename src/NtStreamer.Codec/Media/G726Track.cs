using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// G.726 ADPCM (RFC 3551). Битрейт в имени формата (G726-16/24/32/40); static payload type (2)
/// есть только у G.726-32 в octet-aligned (big-endian) упаковке. FFmpeg даёт два codec ID
/// (adpcm_g726 и adpcm_g726le); little-endian вариант часто встречается в камерах и всегда
/// требует dynamic payload type
/// </summary>
public sealed class G726Track : AudioTrack
{
    /// <summary> Один фрейм 20 мс на канал в RTP-единицах (8 kHz) </summary>
    public const int SamplesPerFrame = 160;

    public bool LittleEndian { get; }

    /// <summary> Бит на сэмпл: 2 (16 kbit/s), 3 (24), 4 (32) или 5 (40 kbit/s) </summary>
    public int BitsPerCodedSample { get; }

    public int Bitrate => BitsPerCodedSample * 8000;

    /// <summary> Размер фрейма 20 мс (160 сэмплов × бит на сэмпл) </summary>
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
