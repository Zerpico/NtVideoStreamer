using System.Buffers.Binary;
using FluentAssertions;
using NtStreamer.Rtmp.Protocol;
using NtStreamer.Rtmp.Transport;

namespace Rtmp.Tests;

public class RtmpChunkReaderTests
{
    [Fact]
    public void Feed_ReassemblesMessageSplitIntoChunks()
    {
        var payload = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        var bytes = BuildMessage(5, 1000, RtmpMessageType.Video, 1, payload, chunkSize: 128);
        var reader = new RtmpChunkReader();
        RtmpMessage? received = null;

        reader.Feed(bytes, m => received = m);

        received!.Value.ChunkStreamId.Should().Be(5);
        received.Value.Timestamp.Should().Be(1000);
        received.Value.Type.Should().Be(RtmpMessageType.Video);
        received.Value.StreamId.Should().Be(1);
        received.Value.Payload.Should().Equal(payload);
    }

    [Fact]
    public void Feed_HandlesSplitTcpReads()
    {
        var bytes = BuildMessage(4, 0, RtmpMessageType.Audio, 1, new byte[200], chunkSize: 128);
        var reader = new RtmpChunkReader();
        var messages = new List<RtmpMessage>();

        foreach (var b in bytes)
            reader.Feed([b], messages.Add);

        messages.Should().ContainSingle();
        messages[0].Payload.Should().HaveCount(200);
    }

    [Fact]
    public void Feed_AppliesSetChunkSize()
    {
        var reader = new RtmpChunkReader();
        var setChunk = BuildMessage(2, 0, RtmpMessageType.SetChunkSize, 0, [0, 0, 0x10, 0], chunkSize: 128);
        var media = BuildMessage(5, 0, RtmpMessageType.Video, 1, new byte[2000], chunkSize: 4096);
        var messages = new List<RtmpMessage>();

        reader.Feed(setChunk, messages.Add);
        reader.Feed(media, messages.Add);

        reader.ChunkSize.Should().Be(4096);
        messages.Should().HaveCount(2);
        messages[1].Payload.Should().HaveCount(2000);
    }

    [Fact]
    public void Feed_RejectsOverlongMessage()
    {
        var reader = new RtmpChunkReader(maxMessageSize: 1024);
        var bytes = BuildMessage(5, 0, RtmpMessageType.Video, 1, new byte[2048], chunkSize: 128);

        Assert.Throws<InvalidDataException>(() => reader.Feed(bytes, _ => { }));
    }

    [Fact]
    public void Feed_ReadsExtendedTimestamp()
    {
        var reader = new RtmpChunkReader();
        var bytes = BuildMessage(5, 0x01000000, RtmpMessageType.Video, 1, new byte[10], chunkSize: 128);
        RtmpMessage? received = null;

        reader.Feed(bytes, m => received = m);

        received!.Value.Timestamp.Should().Be(0x01000000);
    }

    [Fact]
    public void Feed_InterleavesChunkStreams()
    {
        var first = BuildChunks(5, 1, RtmpMessageType.Video, 1, Payload(300), chunkSize: 128);
        var second = BuildChunks(4, 2, RtmpMessageType.Audio, 1, Payload(300), chunkSize: 128);
        var reader = new RtmpChunkReader();
        var messages = new List<RtmpMessage>();

        for (var i = 0; i < Math.Max(first.Count, second.Count); i++)
        {
            if (i < first.Count)
                reader.Feed(first[i], messages.Add);
            if (i < second.Count)
                reader.Feed(second[i], messages.Add);
        }

        messages.Should().HaveCount(2);
        messages.Should().Contain(m => m.ChunkStreamId == 5 && m.Payload.Length == 300);
        messages.Should().Contain(m => m.ChunkStreamId == 4 && m.Payload.Length == 300);
    }

    [Fact]
    public void Feed_AbortDropsPartialMessage()
    {
        var reader = new RtmpChunkReader();
        var partial = BuildChunks(5, 1, RtmpMessageType.Video, 1, Payload(300), chunkSize: 128);
        var abort = BuildMessage(2, 0, RtmpMessageType.Abort, 0, [0, 0, 0, 5], chunkSize: 128);
        var next = BuildMessage(5, 2, RtmpMessageType.Video, 1, Payload(10), chunkSize: 128);
        var messages = new List<RtmpMessage>();

        reader.Feed(partial[0], messages.Add);
        reader.Feed(abort, messages.Add);
        reader.Feed(next, messages.Add);

        messages.Should().ContainSingle(m => m.ChunkStreamId == 5);
        messages.Last().Payload.Should().HaveCount(10);
    }

    [Fact]
    public void Feed_ReusesHeaderForFmt2()
    {
        var reader = new RtmpChunkReader();
        var first = BuildMessage(5, 100, RtmpMessageType.Video, 1, Payload(10), chunkSize: 128);
        var second = new byte[4 + 10];
        second[0] = 0x85;                    // fmt2, csid 5
        second[1] = 0;
        second[2] = 0;
        second[3] = 50;                      // delta
        Payload(10).CopyTo(second, 4);
        var messages = new List<RtmpMessage>();

        reader.Feed(first, messages.Add);
        reader.Feed(second, messages.Add);

        messages.Should().HaveCount(2);
        messages[1].Timestamp.Should().Be(150);
        messages[1].Type.Should().Be(RtmpMessageType.Video);
        messages[1].Payload.Should().HaveCount(10);
    }

    private static byte[] Payload(int length) =>
        Enumerable.Range(0, length).Select(i => (byte)i).ToArray();

    private static byte[] BuildMessage(uint csid, uint timestamp, byte type, uint streamId,
        byte[] payload, int chunkSize) => BuildChunks(csid, timestamp, type, streamId, payload, chunkSize)
        .SelectMany(chunk => chunk)
        .ToArray();

    private static List<byte[]> BuildChunks(uint csid, uint timestamp, byte type, uint streamId,
        byte[] payload, int chunkSize)
    {
        var extended = timestamp >= 0xFFFFFF;
        var chunks = new List<byte[]>();
        var offset = 0;
        var first = true;

        do
        {
            var size = Math.Min(chunkSize, payload.Length - offset);
            var headerSize = first ? 12 + (extended ? 4 : 0) : 1 + (extended ? 4 : 0);
            var chunk = new byte[headerSize + size];
            var pos = 0;

            if (first)
            {
                chunk[pos++] = (byte)csid;
                WriteUInt24(chunk, ref pos, extended ? 0xFFFFFF : timestamp);
                WriteUInt24(chunk, ref pos, (uint)payload.Length);
                chunk[pos++] = type;
                BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(pos), streamId);
                pos += 4;
                first = false;
            }
            else
            {
                chunk[pos++] = (byte)(0xC0 | csid);
            }

            if (extended)
            {
                BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(pos), timestamp);
                pos += 4;
            }

            payload.AsSpan(offset, size).CopyTo(chunk.AsSpan(pos));
            offset += size;
            chunks.Add(chunk);
        } while (offset < payload.Length);

        return chunks;
    }

    private static void WriteUInt24(byte[] buffer, ref int pos, uint value)
    {
        buffer[pos++] = (byte)((value >> 16) & 0xFF);
        buffer[pos++] = (byte)((value >> 8) & 0xFF);
        buffer[pos++] = (byte)(value & 0xFF);
    }
}
