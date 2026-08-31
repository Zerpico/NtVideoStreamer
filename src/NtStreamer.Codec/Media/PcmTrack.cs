using System.Globalization;
using System.Text;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class PcmTrack : AudioTrack
{
    private readonly CodecType _codecType;
    private readonly string _sdpCodecName;

    public override CodecType CodecType => _codecType;
    public override string SdpCodecName => _sdpCodecName;
    public override bool IsConfigReady => true;

    public override int? StaticPayloadType => _codecType == CodecType.PCM_ALAW ? 8 : 0;

    public PcmTrack(CodecType codecType)
    {
        _codecType = codecType;
        _sdpCodecName = codecType == CodecType.PCM_ALAW ? "PCMA" : "PCMU";
        SampleRate = 8000;
        Channels = 1;
        BitsPerSample = 8;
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
