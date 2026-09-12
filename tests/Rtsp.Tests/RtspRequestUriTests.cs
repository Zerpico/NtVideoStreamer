using FluentAssertions;
using NtStreamer.Rtsp.Messages;

namespace Rtsp.Tests;

/// <summary>
/// RFC 2326 позволяет «OPTIONS *» (keep-alive) и относительные REQUEST-URI (Setup/Play
/// отсылаются относительно Content-Base). Свойство RtspUri не должно бросать ни там, ни там.
/// </summary>
public class RtspRequestUriTests
{
    [Fact]
    public void WildcardUri_DoesNotThrow_AndIsFlagged()
    {
        var message = new RtspRequestMessage { Command = "OPTIONS * RTSP/1.0" };

        message.RequestUriIsWildcard.Should().BeTrue();
        var uri = message.RtspUri; // ранее — UriFormatException ("0.0.0.0" без схемы)
        uri.IsAbsoluteUri.Should().BeTrue("sentinel must be a valid absolute Uri for logging");
    }

    [Fact]
    public void RelativeUri_IsPreservedWithoutThrowing()
    {
        var message = new RtspRequestMessage { Command = "SETUP trackID=1 RTSP/1.0" };

        message.RequestUriIsWildcard.Should().BeFalse();
        var uri = message.RtspUri;
        uri.IsAbsoluteUri.Should().BeFalse();
        uri.OriginalString.Should().Be("trackID=1");
    }

    [Fact]
    public void AbsoluteUri_ParsesNormally()
    {
        var message = new RtspRequestMessage { Command = "DESCRIBE rtsp://127.0.0.1:8554/test RTSP/1.0" };

        message.RequestUriIsWildcard.Should().BeFalse();
        var uri = message.RtspUri;
        uri.IsAbsoluteUri.Should().BeTrue();
        uri.AbsolutePath.Should().Be("/test");
    }

    [Fact]
    public void MissingUriToken_BehavesLikeWildcard()
    {
        var message = new RtspRequestMessage { Command = "TEARDOWN" };

        message.RequestUriIsWildcard.Should().BeTrue();
        var act = () => message.RtspUri;
        act.Should().NotThrow();
    }
}
