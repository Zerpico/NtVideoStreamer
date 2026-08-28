using System.Buffers;
using NtStreamer.Codec.Media;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// RTP-пакетизатор MJPEG по RFC 2435.
/// Аналог JPEGRtpEncoder::rtpSendJpeg.
/// </summary>
public sealed class MjpegRtpPacketizer : RtpPacketizer
{
    private readonly MjpegTrack _track;

    public MjpegRtpPacketizer(MjpegTrack track, byte payloadType, int maxPayloadSize = 1400)
        : base(payloadType, maxPayloadSize)
    {
        _track = track ?? throw new ArgumentNullException(nameof(track));
    }

    protected override void PacketizeCore(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        uint rtpTimestamp,
        RtpStreamState state,
        EmitDelegate emit)
    {
        // Если ваш пайплайн гарантированно вызывает MjpegTrack.TryUpdateFromAccessUnit
        // перед Packetize, можно использовать _track.CurrentFrame.
        //
        // Здесь я использую TryGetFrameInfo, чтобы пакетизатор был безопасен
        // даже если трек по какой-то причине не был обновлён заранее.
        if (!_track.TryGetFrameInfo(accessUnit, out var frame) || frame is null)
            return;

        var auSpan = accessUnit.Span;

        if (frame.ScanOffset > auSpan.Length)
            return;

        int payloadLength = Math.Min(frame.ScanDataLength, auSpan.Length - frame.ScanOffset);
        if (payloadLength <= 0)
            return;

        var payload = auSpan.Slice(frame.ScanOffset, payloadLength);

        int qtableCount = frame.QuantizationTables.Count;
        if (qtableCount == 0)
            return;

        bool hasDri = (frame.RtpType & 0x40) != 0;

        int offset = 0;

        while (offset < payload.Length)
        {
            // RFC 2435 fragment offset is 24-bit.
            if (offset > 0xFFFFFF)
                return;

            int jpegHeaderSize = 8; // main header

            if (offset == 0)
            {
                // Quantization table header:
                // MBZ + precision + length + tables
                jpegHeaderSize += 4 + 64 * qtableCount;
            }

            if (hasDri)
            {
                // Restart interval header
                jpegHeaderSize += 4;
            }

            int maxFragmentLength = MaxPayloadSize - RtpHeader.HeaderSize - jpegHeaderSize;
            if (maxFragmentLength <= 0)
                return;

            int fragmentLength = Math.Min(maxFragmentLength, payload.Length - offset);
            bool isLastFragment = offset + fragmentLength == payload.Length;

            int packetSize = RtpHeader.HeaderSize + jpegHeaderSize + fragmentLength;

            var buffer = ArrayPool<byte>.Shared.Rent(packetSize);

            try
            {
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    marker: isLastFragment,
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp,
                    ssrc: state.Ssrc);

                int pos = RtpHeader.HeaderSize;

                // ==========================
                // Main JPEG header (8 bytes)
                // ==========================

                // Reserved byte.
                buffer[pos++] = 0;

                // Fragment offset (24 bit, big endian).
                WriteBe24(buffer.AsSpan(pos, 3), offset);
                pos += 3;

                // Type.
                buffer[pos++] = frame.RtpType;

                // Q = 255: quantization tables are carried in this packet or cached.
                buffer[pos++] = 255;

                // Width / Height in 8x8 blocks.
                buffer[pos++] = frame.WidthInBlocks;
                buffer[pos++] = frame.HeightInBlocks;

                // ==========================
                // Restart interval header
                // ==========================
                if (hasDri)
                {
                    WriteBe16(buffer.AsSpan(pos, 2), frame.RestartInterval);
                    pos += 2;

                    // F=1, L=0xFFFF как в оригинале: 0xFF 0xFF.
                    buffer[pos++] = 0xFF;
                    buffer[pos++] = 0xFF;
                }

                // ==========================
                // Quantization table header
                // ==========================
                if (offset == 0)
                {
                    // MBZ.
                    buffer[pos++] = 0;

                    // Precision: 0 = 8-bit.
                    buffer[pos++] = 0;

                    ushort qtablesLength = checked((ushort)(64 * qtableCount));
                    WriteBe16(buffer.AsSpan(pos, 2), qtablesLength);
                    pos += 2;

                    for (int i = 0; i < qtableCount; i++)
                    {
                        var table = frame.QuantizationTables[i];
                        table.AsSpan(0, 64).CopyTo(buffer.AsSpan(pos, 64));
                        pos += 64;
                    }
                }

                // ==========================
                // JPEG scan data fragment
                // ==========================
                payload.Slice(offset, fragmentLength).CopyTo(buffer.AsSpan(pos, fragmentLength));

                emit(buffer.AsSpan(0, packetSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += fragmentLength;
        }
    }

    private static void WriteBe16(Span<byte> destination, ushort value)
    {
        destination[0] = (byte)(value >> 8);
        destination[1] = (byte)(value & 0xFF);
    }

    private static void WriteBe24(Span<byte> destination, int value)
    {
        destination[0] = (byte)((value >> 16) & 0xFF);
        destination[1] = (byte)((value >> 8) & 0xFF);
        destination[2] = (byte)(value & 0xFF);
    }
}