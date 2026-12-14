using System.Buffers.Binary;

namespace NtStreamer.Rtmp.Transport;

/// <summary>
/// Пишет RTMP-сообщение чанками: первый — fmt0, продолжения — fmt3.
/// Состояния между вызовами нет, поэтому writer можно вызывать из разных потоков.
/// </summary>
public sealed class RtmpChunkWriter
{
    public const uint MaxPayloadSize = 0xFFFFFF;
    public const int MaxFirstHeaderSize = 18;
    public const int MaxContinuationHeaderSize = 7;
    private const uint ExtendedTimestampMarker = 0xFFFFFF;

    public RtmpChunkWriter(uint chunkSize = 4096)
    {
        if (chunkSize is < 64 or > 8 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(chunkSize));
        ChunkSize = chunkSize;
    }

    public uint ChunkSize { get; }

    public int GetRequiredSize(uint chunkStreamId, uint timestamp, int payloadLength)
    {
        ValidatePayloadLength(payloadLength);

        var extended = timestamp >= ExtendedTimestampMarker;
        var chunks = payloadLength == 0 ? 1 : (payloadLength + (int)ChunkSize - 1) / (int)ChunkSize;
        var firstHeader = BasicHeaderSize(chunkStreamId) + 11 + (extended ? 4 : 0);
        var continuationHeader = BasicHeaderSize(chunkStreamId) + (extended ? 4 : 0);

        return firstHeader + payloadLength + (chunks - 1) * continuationHeader;
    }

    public int Write(uint chunkStreamId, uint timestamp, byte messageType, uint streamId,
        ReadOnlySpan<byte> payload, Span<byte> destination)
    {
        ValidatePayloadLength(payload.Length);
        ValidateChunkStreamId(chunkStreamId);

        var required = GetRequiredSize(chunkStreamId, timestamp, payload.Length);
        if (destination.Length < required)
            throw new ArgumentException($"Destination must be at least {required} bytes.", nameof(destination));

        var position = WriteFirstHeader(destination, chunkStreamId, timestamp, messageType, streamId, payload.Length);

        var offset = 0;
        while (offset < payload.Length)
        {
            var size = Math.Min((int)ChunkSize, payload.Length - offset);
            payload.Slice(offset, size).CopyTo(destination[position..]);
            position += size;
            offset += size;

            if (offset < payload.Length)
                position += WriteContinuationHeader(destination[position..], chunkStreamId, timestamp);
        }

        return position;
    }

    public int WriteFirstHeader(Span<byte> destination, uint chunkStreamId, uint timestamp,
        byte messageType, uint streamId, int payloadLength)
    {
        ValidatePayloadLength(payloadLength);
        ValidateChunkStreamId(chunkStreamId);

        var extended = timestamp >= ExtendedTimestampMarker;
        var required = BasicHeaderSize(chunkStreamId) + 11 + (extended ? 4 : 0);
        if (destination.Length < required)
            throw new ArgumentException($"Destination must be at least {required} bytes.", nameof(destination));

        var position = 0;
        WriteBasicHeader(destination, ref position, fmt: 0, chunkStreamId);
        WriteUInt24(destination, ref position, extended ? ExtendedTimestampMarker : timestamp);
        WriteUInt24(destination, ref position, (uint)payloadLength);
        destination[position++] = messageType;
        BinaryPrimitives.WriteUInt32LittleEndian(destination[position..], streamId);
        position += 4;
        if (extended)
        {
            BinaryPrimitives.WriteUInt32BigEndian(destination[position..], timestamp);
            position += 4;
        }

        return position;
    }

    public int WriteContinuationHeader(Span<byte> destination, uint chunkStreamId, uint timestamp)
    {
        ValidateChunkStreamId(chunkStreamId);

        var extended = timestamp >= ExtendedTimestampMarker;
        var required = BasicHeaderSize(chunkStreamId) + (extended ? 4 : 0);
        if (destination.Length < required)
            throw new ArgumentException($"Destination must be at least {required} bytes.", nameof(destination));

        var position = 0;
        WriteBasicHeader(destination, ref position, fmt: 3, chunkStreamId);
        if (extended)
        {
            BinaryPrimitives.WriteUInt32BigEndian(destination[position..], timestamp);
            position += 4;
        }

        return position;
    }

    private static void ValidateChunkStreamId(uint chunkStreamId)
    {
        if (chunkStreamId is < 2 or > 65599)
            throw new ArgumentOutOfRangeException(nameof(chunkStreamId));
    }

    private static void ValidatePayloadLength(int length)
    {
        if (length < 0 || length > MaxPayloadSize)
            throw new ArgumentOutOfRangeException(nameof(length),
                $"RTMP payload must be between 0 and {MaxPayloadSize} bytes.");
    }

    private static int BasicHeaderSize(uint csid) => csid switch
    {
        < 64 => 1,
        < 320 => 2,
        _ => 3
    };

    private static void WriteBasicHeader(Span<byte> destination, ref int position, byte fmt, uint csid)
    {
        var prefix = (byte)(fmt << 6);

        if (csid < 64)
        {
            destination[position++] = (byte)(prefix | csid);
        }
        else if (csid < 320)
        {
            destination[position++] = (byte)(prefix | 0);
            destination[position++] = (byte)(csid - 64);
        }
        else
        {
            destination[position++] = (byte)(prefix | 1);
            var value = csid - 64;
            destination[position++] = (byte)(value & 0xFF);
            destination[position++] = (byte)((value >> 8) & 0xFF);
        }
    }

    private static void WriteUInt24(Span<byte> destination, ref int position, uint value)
    {
        destination[position++] = (byte)((value >> 16) & 0xFF);
        destination[position++] = (byte)((value >> 8) & 0xFF);
        destination[position++] = (byte)(value & 0xFF);
    }
}
