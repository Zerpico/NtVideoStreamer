using System.Buffers;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// MP3 (MPEG Audio) RTP-пакетизатор по RFC 5219.
///
/// MPEG Audio-specific header (4 байта): MBZ(16) | Frag_offset(16):
///  0                   1                   2                   3
///  0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
/// |             MBZ               |            Frag_offset        |
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
/// </summary>
public sealed class Mp3RtpPacketizer : RtpPacketizer
{
    private const int Mp3HeaderSize = 4;

    public Mp3RtpPacketizer(byte payloadType, int maxPayloadSize = 1400)
        : base(payloadType, maxPayloadSize)
    {
    }

    protected override void PacketizeCore(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        uint rtpTimestamp,
        RtpStreamState state,
        EmitDelegate emit)
    {
        var data = accessUnit.Span;
        if (data.IsEmpty)
            return;

        var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize - Mp3HeaderSize;
        var offset = 0;

        while (offset < data.Length)
        {
            var remaining = data.Length - offset;
            var payloadSize = Math.Min(remaining, maxPayload);
            var isLast = (offset + payloadSize == data.Length);

            var totalSize = RtpHeader.HeaderSize + Mp3HeaderSize + payloadSize;
            var buffer = ArrayPool<byte>.Shared.Rent(totalSize);

            try
            {
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    marker: isLast,
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp,
                    ssrc: state.Ssrc);

                // MPEG Audio-specific header (4 bytes)
                var headerOffset = RtpHeader.HeaderSize;
                buffer[headerOffset++] = 0; // MBZ high byte
                buffer[headerOffset++] = 0; // MBZ low byte
                buffer[headerOffset++] = (byte)(offset >> 8); // Frag_offset high byte
                buffer[headerOffset++] = (byte)(offset & 0xFF); // Frag_offset low byte

                data.Slice(offset, payloadSize).CopyTo(buffer.AsSpan(headerOffset));

                emit(buffer.AsSpan(0, totalSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += payloadSize;
        }
    }
}
