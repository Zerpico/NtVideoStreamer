using FluentAssertions;
using NtStreamer.Rtmp.Transport;

namespace Rtmp.Tests;

public class RtmpHandshakeTests
{
    [Fact]
    public void Feed_CompletesAndEchoesC1InS2()
    {
        var c1 = Enumerable.Range(0, 1536).Select(i => (byte)(i % 251)).ToArray();
        var data = new byte[1 + 1536 + 1536 + 1];
        data[0] = 3;
        c1.CopyTo(data, 1);
        data[^1] = 0xAA;

        var handshake = new RtmpHandshake();
        var result = handshake.Feed(data);

        handshake.IsComplete.Should().BeTrue();
        result.Response!.Length.Should().Be(1 + 1536 + 1536);
        result.Response[0].Should().Be(3);
        result.Response[(1 + 1536)..].Should().Equal(c1);
        result.Remainder.ToArray().Should().Equal(0xAA);
    }

    [Fact]
    public void Feed_HandlesByteByByte()
    {
        var handshake = new RtmpHandshake();
        var data = new byte[1 + 1536 + 1536];
        data[0] = 3;
        byte[]? response = null;

        foreach (var b in data)
        {
            var result = handshake.Feed([b]);
            response ??= result.Response;
        }

        handshake.IsComplete.Should().BeTrue();
        response.Should().NotBeNull();
    }

    [Fact]
    public void Feed_SendsResponseBeforeC2()
    {
        var data = new byte[1 + 1536];
        data[0] = 3;

        var handshake = new RtmpHandshake();
        var result = handshake.Feed(data);

        handshake.IsComplete.Should().BeFalse();
        result.Response.Should().NotBeNull();
    }

    [Fact]
    public void Feed_RejectsUnknownVersion()
    {
        var data = new byte[1 + 1536];
        data[0] = 6;

        Assert.Throws<InvalidDataException>(() => new RtmpHandshake().Feed(data));
    }
}
