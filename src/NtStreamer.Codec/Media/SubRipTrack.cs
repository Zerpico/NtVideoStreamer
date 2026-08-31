using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class SubRipTrack : SubtitleTrack
{
    public override CodecType CodecType => CodecType.SUBRIP;
    public override string SdpCodecName => "SRT";
    public override bool IsConfigReady => true;

    public SubRipTrack()
    {
        TimebaseNum = 1;
        TimebaseDen = 1000;
    }

    public void SetLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language) || language.Length != 3)
            return;
        Language = language.ToLowerInvariant();
    }

    public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
}
