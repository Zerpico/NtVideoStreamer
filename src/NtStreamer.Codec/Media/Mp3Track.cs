using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class Mp3Track : AudioTrack
{
    private readonly CodecType _codecType;

    public override CodecType CodecType => _codecType;
    public override string SdpCodecName => "MPA";
    public override bool IsConfigReady => SampleRate > 0;
    public override int? StaticPayloadType => 14;

    public Mp3Track(CodecType codecType = CodecType.MP3)
    {
        if (codecType is not (CodecType.MP3 or CodecType.MP2))
            throw new ArgumentException("Mp3Track supports MP3 and MP2 (MPEG audio layers share the MPA payload format).");

        _codecType = codecType;
        SampleRate = 44100;
        Channels = 2;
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
