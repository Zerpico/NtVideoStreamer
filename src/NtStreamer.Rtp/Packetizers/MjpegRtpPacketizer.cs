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
        var frame = _track.CurrentFrame;
        if (frame == null)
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
            if (offset > 0xFFFFFF)
                return;

            int jpegHeaderSize = 8;
            if (offset == 0)
                jpegHeaderSize += 4 + 64 * qtableCount;
            if (hasDri)
                jpegHeaderSize += 4;

            int maxFragment = MaxPayloadSize - RtpHeader.HeaderSize - jpegHeaderSize;
            if (maxFragment <= 0)
                return;

            int fragmentLength = Math.Min(maxFragment, payload.Length - offset);
            bool isLastFragment = (offset + fragmentLength == payload.Length);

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

                // Main JPEG Header (8 bytes)
                buffer[pos++] = 0;
                WriteBe24(buffer.AsSpan(pos, 3), offset);
                pos += 3;
                buffer[pos++] = frame.RtpType;
                buffer[pos++] = 255;
                buffer[pos++] = frame.WidthInBlocks;
                buffer[pos++] = frame.HeightInBlocks;

                // Restart Interval Header
                if (hasDri)
                {
                    WriteBe16(buffer.AsSpan(pos, 2), frame.RestartInterval);
                    pos += 2;
                    buffer[pos++] = 0xFF;
                    buffer[pos++] = 0xFF;
                }

                // Quantization Table Header (first fragment only)
                if (offset == 0)
                {
                    buffer[pos++] = 0;
                    buffer[pos++] = 0;
                    WriteBe16(buffer.AsSpan(pos, 2), (ushort)(64 * qtableCount));
                    pos += 2;

                    for (int i = 0; i < qtableCount; i++)
                    {
                        frame.QuantizationTables[i].AsSpan(0, 64)
                            .CopyTo(buffer.AsSpan(pos, 64));
                        pos += 64;
                    }
                }

                // Payload Data
                payload.Slice(offset, fragmentLength)
                    .CopyTo(buffer.AsSpan(pos, fragmentLength));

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