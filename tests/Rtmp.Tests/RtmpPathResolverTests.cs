using FluentAssertions;
using NtStreamer.Rtmp.Media;

namespace Rtmp.Tests;

public class RtmpPathResolverTests
{
    [Theory]
    [InlineData("live", "cams/front", "cams/front")]
    [InlineData("live/cams", "cam", "cams/cam")]
    [InlineData("live/cams/cam", "", "cams/cam")]
    [InlineData("cam", "", "cam")]
    [InlineData("cams", "front", "cams/front")]
    [InlineData("live", "", null)]
    [InlineData("", "", null)]
    [InlineData(" live ", " /cam/ ", "cam")]
    [InlineData("live", "cam?token=1", "cam")]
    [InlineData("live", "%D0%BA%D0%B0%D0%BC", "кам")]
    public void Resolve_NormalizesClientUrlParts(string app, string playpath, string? expected)
    {
        RtmpPathResolver.Resolve(app, playpath).Should().Be(expected);
    }

    [Fact]
    public void Resolve_LiveIsCaseInsensitive()
    {
        RtmpPathResolver.Resolve("LIVE", "cam").Should().Be("cam");
    }

    [Fact]
    public void Resolve_ChannelNamedLiveIsReachable()
    {
        RtmpPathResolver.Resolve("live", "live").Should().Be("live");
    }
}
