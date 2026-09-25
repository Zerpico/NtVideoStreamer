using System.Buffers;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// VP8 RTP-пакетизатор по RFC 7741.
///
/// VP8 payload descriptor (минимальный 1 байт): X|R|N|S|R|PID, 
/// причём X=R=N=0, S=1 на первом пакете кадра (start of partition)
///        0 1 2 3 4 5 6 7
///       +-+-+-+-+-+-+-+-+
///       |X|R|N|S|R| PID | (REQUIRED)
///       +-+-+-+-+-+-+-+-+
/// X:   |I|L|T|K| RSV   | (OPTIONAL)
///       +-+-+-+-+-+-+-+-+
/// I:   |M| PictureID   | (OPTIONAL)
///       +-+-+-+-+-+-+-+-+
///       |   PictureID   |
///       +-+-+-+-+-+-+-+-+
/// </summary>
public sealed class Vp8RtpPacketizer : RtpPacketizer
{
    private int _pictureId;
    private const int Vp8HeaderSize = 1;

    public Vp8RtpPacketizer(byte payloadType, int maxPayloadSize = 1400)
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

        var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize - Vp8HeaderSize;
        var offset = 0;
        var isFirst = true;

        while (offset < data.Length)
        {
            var remaining = data.Length - offset;
            var payloadSize = Math.Min(remaining, maxPayload);
            var isLast = (offset + payloadSize == data.Length);

            var totalSize = RtpHeader.HeaderSize + Vp8HeaderSize + payloadSize;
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

                // VP8 payload descriptor
                // X=0 (no extension), R=0, N=0 (reference frame), S=1 if first, R=0, PID=0
                byte flags = 0;
                if (isFirst)
                    flags |= 0x10; // S bit (start of partition)

                buffer[RtpHeader.HeaderSize] = flags;

                data.Slice(offset, payloadSize).CopyTo(buffer.AsSpan(RtpHeader.HeaderSize + Vp8HeaderSize));

                emit(buffer.AsSpan(0, totalSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += payloadSize;
            isFirst = false;
        }
    }
}
