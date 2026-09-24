using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// Linear 16-bit PCM (RFC 3551 "L16", static payload types 10 = stereo / 11 = mono).
/// RTP payload должен быть big-endian, а файлы чаще несут PCM_S16LE, поэтому пакетизатор
/// делает byte-swap при LittleEndianSource. Порядок сэмплов иначе сохраняется, рез - по 20 мс.
/// </summary>
public sealed class L16Track : AudioTrack
{
    private readonly bool _littleEndianSource;

    /// <summary> True, если источник PCM_S16LE и нужен byte-swap под RTP (network order) </summary>
    public bool LittleEndianSource => _littleEndianSource;

    public override CodecType CodecType => _littleEndianSource ? CodecType.PCM_S16LE : CodecType.PCM_S16BE;
    public override string SdpCodecName => "L16";
    public override bool IsConfigReady => true;

    public override int? StaticPayloadType => Channels >= 2 ? 10 : 11;

    /// <summary> Один sample frame = 2 байта на канал (рез по сэмплам; RTP несёт много за пакет) </summary>
    public int BytesPerFrame => 2 * Math.Max(1, Channels);

    /// <summary> Фрейм - один сэмпл на канал, так что RTP-таймстемп растёт на 1 за фрейм </summary>
    public const int SamplesPerFrame = 1;

    public L16Track(bool littleEndianSource)
    {
        _littleEndianSource = littleEndianSource;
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
          .Append('/').Append(SampleRate.ToString(CultureInfo.InvariantCulture))
          .Append('/').Append(Channels.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
