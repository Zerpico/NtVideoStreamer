using FluentAssertions;
using NtStreamer.Rtmp.Transport;

namespace Rtmp.Tests;

public class RtmpChunkWriterTests
{
    [Fact]
    public void Write_ChunkedMessage_HasFmt0ThenFmt3Continuations()
    {
        var payload = new byte[5000];
        var writer = new RtmpChunkWriter(chunkSize: 4096);
        var buffer = new byte[writer.GetRequiredSize(5, 1234, payload.Length)];

        var written = writer.Write(5, 1234, 9, 1, payload, buffer);

        written.Should().Be(buffer.Length);
        buffer[0].Should().Be(0x05);                 // fmt0, csid 5
        buffer[1..4].Should().Equal(0, 0x04, 0xD2);  // 1234
        buffer[4..7].Should().Equal(0, 0x13, 0x88);  // 5000
        buffer[7].Should().Be(9);
        buffer[8..12].Should().Equal(1, 0, 0, 0);    // stream id LE
        buffer[12 + 4096].Should().Be(0xC5);         // fmt3 continuation
    }

    [Fact]
    public void Write_UsesExtendedTimestamp()
    {
        var writer = new RtmpChunkWriter(chunkSize: 4096);
        var payload = new byte[10];
        var buffer = new byte[writer.GetRequiredSize(4, 0x01000000, payload.Length)];

        writer.Write(4, 0x01000000, 8, 1, payload, buffer);

        buffer[1..4].Should().Equal(0xFF, 0xFF, 0xFF);
        buffer[12..16].Should().Equal(0x01, 0x00, 0x00, 0x00);
    }

    [Fact]
    public void Write_EncodesMultiByteChunkStreamId()
    {
        var writer = new RtmpChunkWriter(chunkSize: 4096);
        var payload = new byte[1];
        var buffer = new byte[writer.GetRequiredSize(64, 0, payload.Length)];

        writer.Write(64, 0, 9, 1, payload, buffer);

        buffer[0].Should().Be(0x00);
        buffer[1].Should().Be(0x00);
    }

    [Theory]
    [InlineData(5u, 1234u, 1u, 5000)]
    [InlineData(64u, 0x01000000u, 1u, 100)]
    [InlineData(5u, 0u, 1u, 0)]
    public void HeaderMethods_ProduceSameFrameAsWrite(uint chunkStreamId, uint timestamp,
        uint streamId, int payloadLength)
    {
        var payload = new byte[payloadLength];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = (byte)i;
        var writer = new RtmpChunkWriter(chunkSize: 4096);
        var expected = new byte[writer.GetRequiredSize(chunkStreamId, timestamp, payloadLength)];
        writer.Write(chunkStreamId, timestamp, 9, streamId, payload, expected);

        var actual = new List<byte>();
        Span<byte> header = stackalloc byte[32];
        var first = writer.WriteFirstHeader(header, chunkStreamId, timestamp, 9, streamId, payloadLength);
        actual.AddRange(header[..first].ToArray());

        var offset = 0;
        while (offset < payloadLength)
        {
            if (offset > 0)
            {
                var continuation = writer.WriteContinuationHeader(header, chunkStreamId, timestamp);
                actual.AddRange(header[..continuation].ToArray());
            }

            var size = Math.Min((int)writer.ChunkSize, payloadLength - offset);
            actual.AddRange(payload.AsSpan(offset, size).ToArray());
            offset += size;
        }

        actual.Should().Equal(expected);
    }

    [Fact]
    public void Write_RejectsPayloadLargerThan24Bits()
    {
        var writer = new RtmpChunkWriter(chunkSize: 4096);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            writer.GetRequiredSize(5, 0, 0x1000000));
    }
}
