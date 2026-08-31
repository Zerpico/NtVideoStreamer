using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

public sealed class WebVttTrack : SubtitleTrack
{
    public override CodecType CodecType => CodecType.WEBVTT;
    public override string SdpCodecName => "WEBVTT";
    public override bool IsConfigReady => true;

    public WebVttTrack()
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
