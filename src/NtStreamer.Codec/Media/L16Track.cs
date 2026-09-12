using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// Linear 16-bit PCM (RFC 3551 "L16", static payload types 10 = stereo / 11 = mono).
/// The RTP payload must be big-endian; files carry PCM_S16LE far more often than PCM_S16BE,
/// so the packetizer byte-swaps when <see cref="LittleEndianSource"/> is set. Sample order is
/// preserved otherwise, and splitting happens on 20 ms frame boundaries.
/// </summary>
public sealed class L16Track : AudioTrack
{
    private readonly bool _littleEndianSource;

    /// <summary> True when the source is PCM_S16LE and must be byte-swapped for RTP (network order). </summary>
    public bool LittleEndianSource => _littleEndianSource;

    public override CodecType CodecType => _littleEndianSource ? CodecType.PCM_S16LE : CodecType.PCM_S16BE;
    public override string SdpCodecName => "L16";
    public override bool IsConfigReady => true;

    public override int? StaticPayloadType => Channels >= 2 ? 10 : 11;

    /// <summary> One sample frame = 2 bytes per channel (sample-aligned splitting; RTP carries many per packet). </summary>
    public int BytesPerFrame => 2 * Math.Max(1, Channels);

    /// <summary> A frame is one sample per channel, so the RTP timestamp advances by 1 per frame. </summary>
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
