using System.Buffers;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// MPEG-2 Video RTP-пакетизатор по RFC 2250 Section 3.4.
///
/// MPEG Video-specific header (4 байта): MBZ, T, TR, AN, N, S, B, E, P, FBV, BFC, FFV, FFC:
///  0                   1                   2                   3
///  0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
/// |    MBZ  |T|         TR        |AN|N|S|B|E|  P  | | BFC | | FFC |
/// +-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
///                                                    FBV     FFV
/// Из ES вытаскиваем picture info (sequence header, temporal ref, тип кадра).
/// </summary>
public sealed class Mpeg2RtpPacketizer : RtpPacketizer
{
    private const int Mpeg2HeaderSize = 4;

    public Mpeg2RtpPacketizer(byte payloadType, int maxPayloadSize = 1400)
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

        // Parse picture info from MPEG-2 stream
        var pictureInfo = ParsePictureInfo(data);

        var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize - Mpeg2HeaderSize;
        var offset = 0;

        while (offset < data.Length)
        {
            var isFirst = (offset == 0);
            var remaining = data.Length - offset;
            var payloadSize = Math.Min(remaining, maxPayload);
            var isLast = (offset + payloadSize == data.Length);

            var totalSize = RtpHeader.HeaderSize + Mpeg2HeaderSize + payloadSize;
            var buffer = ArrayPool<byte>.Shared.Rent(totalSize);

            try
            {
                // Write RTP header
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    marker: isLast, // Mark bit set on last packet of frame
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp,
                    ssrc: state.Ssrc);

                // Write MPEG Video-specific header
                WriteMpeg2Header(
                    buffer.AsSpan(RtpHeader.HeaderSize, Mpeg2HeaderSize),
                    pictureInfo,
                    isFirst,
                    isLast);

                // Copy ES data
                data.Slice(offset, payloadSize).CopyTo(buffer.AsSpan(RtpHeader.HeaderSize + Mpeg2HeaderSize));

                emit(buffer.AsSpan(0, totalSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += payloadSize;
        }
    }

    private readonly struct PictureInfo
    {
        public readonly ushort TemporalRef;
        public readonly byte PictureType;
        public readonly bool HasSequenceHeader;
        public readonly byte Fbv;
        public readonly byte Bfc;
        public readonly byte Ffv;
        public readonly byte Ffc;

        public PictureInfo(ushort temporalRef, byte pictureType, bool hasSeqHeader,
                          byte fbv, byte bfc, byte ffv, byte ffc)
        {
            TemporalRef = temporalRef;
            PictureType = pictureType;
            HasSequenceHeader = hasSeqHeader;
            Fbv = fbv;
            Bfc = bfc;
            Ffv = ffv;
            Ffc = ffc;
        }
    }

    private static PictureInfo ParsePictureInfo(ReadOnlySpan<byte> data)
    {
        ushort temporalRef = 0;
        byte pictureType = 0;
        byte fbv = 0, bfc = 0, ffv = 0, ffc = 0;

        bool hasSeqHeader = false;

        // Check for sequence header: 00 00 01 B3
        for (int i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == 0x00 && data[i + 1] == 0x00 &&
                data[i + 2] == 0x01 && data[i + 3] == 0xB3)
            {
                hasSeqHeader = true;
                break;
            }
        }

        // Find picture start code: 00 00 01 00
        for (int i = 0; i + 5 < data.Length; i++)
        {
            if (data[i] == 0x00 && data[i + 1] == 0x00 &&
                data[i + 2] == 0x01 && data[i + 3] == 0x00)
            {
                // temporal_reference: 10 bits, picture_coding_type: 3 bits
                temporalRef = (ushort)((data[i + 4] << 2) | ((data[i + 5] >> 6) & 0x03));
                pictureType = (byte)((data[i + 5] >> 3) & 0x07);

                // Parse motion vector codes after vbv_delay
                if (i + 8 < data.Length)
                {
                    byte extraByte = data[i + 8];
                    if (pictureType == 2 || pictureType == 3) // P or B frame
                    {
                        ffv = (byte)((extraByte >> 2) & 0x01);
                        ffc = (byte)((extraByte & 0x03) << 1);
                        if (i + 9 < data.Length)
                            ffc |= (byte)((data[i + 9] >> 7) & 0x01);
                    }
                    if (pictureType == 3) // B frame
                    {
                        if (i + 9 < data.Length)
                        {
                            fbv = (byte)((data[i + 9] >> 6) & 0x01);
                            bfc = (byte)((data[i + 9] >> 3) & 0x07);
                        }
                    }
                }
                break;
            }
        }

        return new PictureInfo(temporalRef, pictureType, hasSeqHeader, fbv, bfc, ffv, ffc);
    }

    private static void WriteMpeg2Header(
        Span<byte> header,
        PictureInfo info,
        bool isBeginOfSlice,
        bool isEndOfSlice)
    {
        // Byte 0: MBZ(5) + T(1) + TR high 2 bits
        // T = 0 (no MPEG-2 extension header)
        header[0] = (byte)((info.TemporalRef >> 8) & 0x03);

        // Byte 1: TR low 8 bits
        header[1] = (byte)(info.TemporalRef & 0xFF);

        // Byte 2: AN(1) + N(1) + S(1) + B(1) + E(1) + P(3)
        byte byte2 = 0;
        if (info.HasSequenceHeader)
            byte2 |= 0x20; // S bit
        if (isBeginOfSlice)
            byte2 |= 0x10; // B bit
        if (isEndOfSlice)
            byte2 |= 0x08; // E bit
        byte2 |= (byte)(info.PictureType & 0x07);
        header[2] = byte2;

        // Byte 3: FBV(1) + BFC(3) + FFV(1) + FFC(3)
        header[3] = (byte)(
            ((info.Fbv & 0x01) << 7) |
            ((info.Bfc & 0x07) << 4) |
            ((info.Ffv & 0x01) << 3) |
            (info.Ffc & 0x07));
    }
}
