using System.Text;
using FluentAssertions;
using NtStreamer.Delivery.Hls;

namespace Hls.Tests;

public sealed class HlsManifestBuilderTests
{
    [Fact]
    public void MasterPlaylist_ContainsVariantStreamAndAudioCodecs()
    {
        var bytes = HlsMasterPlaylistBuilder.Build(
        [
            new HlsVariantManifestInfo(
                "main", 4_000_000, 1920, 1080, 29.97,
                "avc1.640028,mp4a.40.2", "main/media.m3u8")
        ]);

        var text = Encoding.UTF8.GetString(bytes);
        text.Should().StartWith("#EXTM3U\n");
        text.Should().Contain("#EXT-X-VERSION:7");
        text.Should().Contain(
            "#EXT-X-STREAM-INF:BANDWIDTH=4000000,RESOLUTION=1920x1080,FRAME-RATE=29.97,CODECS=\"avc1.640028,mp4a.40.2\"\nmain/media.m3u8");
    }

    [Fact]
    public void MediaPlaylist_ContainsMapTimelineAndSegmentUrls()
    {
        var bytes = HlsMediaPlaylistBuilder.Build(
            "pres1",
            [
                new HlsMediaSegmentInfo(10, 2.0),
                new HlsMediaSegmentInfo(11, 2.5)
            ],
            mediaSequence: 10,
            targetDurationSeconds: 3,
            discontinuitySequence: 2);

        var text = Encoding.UTF8.GetString(bytes);
        text.Should().Contain("#EXT-X-TARGETDURATION:3\n");
        text.Should().Contain("#EXT-X-MEDIA-SEQUENCE:10\n");
        text.Should().Contain("#EXT-X-DISCONTINUITY-SEQUENCE:2\n");
        text.Should().Contain("#EXT-X-MAP:URI=\"init/pres1\"\n");
        text.Should().Contain("#EXTINF:2.000,\nsegments/pres1/10.m4s\n");
        text.Should().Contain("#EXTINF:2.500,\nsegments/pres1/11.m4s\n");
        text.Should().NotContain("#EXT-X-ENDLIST");
    }
}
