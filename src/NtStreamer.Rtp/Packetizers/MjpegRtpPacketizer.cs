using System.Buffers;
using NtStreamer.Core.Models;

namespace NtStreamer.Rtp.Packetizers;

/// <summary>
/// MJPEG RTP packetizer according to RFC 2435.
/// Based on ZLMediaKit implementation.
/// </summary>
public sealed class MjpegRtpPacketizer : RtpPacketizer
{
    private const int JpegHeaderSize = 8;
    private const int JFIFHeaderSize = 20; // Fixed JFIF header size
    private readonly VideoTrack _track;

    // JPEG marker codes
    private const byte SOI = 0xD8;
    private const byte EOI = 0xD9;
    private const byte SOS = 0xDA;
    private const byte DQT = 0xDB;
    private const byte SOF0 = 0xC0;

    public MjpegRtpPacketizer(VideoTrack track, byte payloadType, int maxPayloadSize = 1400)
        : base(payloadType, maxPayloadSize)
    {
        _track = track;
    }

    protected override void PacketizeCore(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        uint rtpTimestamp,
        RtpStreamState state,
        EmitDelegate emit)
    {
        var jpegData = accessUnit.Span;
        if (jpegData.IsEmpty)
            return;

        // Parse JPEG to extract quantization tables and find scan data
        if (!ParseJpeg(jpegData, out var quantizationTables, out var scanDataOffset, out var width, out var height))
            return;

        var scanData = jpegData.Slice(scanDataOffset);
        
        // Remove EOI marker at the end if present
        var dataLength = scanData.Length;
        for (var i = dataLength - 2; i >= 0; i--)
        {
            if (scanData[i] == 0xFF && scanData[i + 1] == EOI)
            {
                dataLength = i;
                break;
            }
        }

        if (dataLength <= 0)
            return;

        var type = 1; // Type 1 = JPEG baseline (4:2:2)
        var q = 255; // Q=255 means use quantization tables from stream
        var widthBlocks = (byte)Math.Min(255, width / 8);
        var heightBlocks = (byte)Math.Min(255, height / 8);
        var nbQTables = quantizationTables.Count;

        var offset = 0;

        while (offset < dataLength)
        {
            // Calculate header size for this packet
            var hdrSize = JpegHeaderSize;
            if (offset == 0 && nbQTables > 0)
                hdrSize += 4 + 64 * nbQTables; // Quantization table header + tables

            var maxPayload = MaxPayloadSize - RtpHeader.HeaderSize - hdrSize;
            var remaining = dataLength - offset;
            var payloadSize = Math.Min(remaining, maxPayload);
            var isLast = (offset + payloadSize == dataLength);

            var totalSize = RtpHeader.HeaderSize + hdrSize + payloadSize;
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

                var p = RtpHeader.HeaderSize;

                // Main JPEG header (8 bytes)
                buffer[p++] = 0; // Type-specific (reserved)
                buffer[p++] = (byte)((offset >> 16) & 0xFF); // Fragment offset high byte
                buffer[p++] = (byte)((offset >> 8) & 0xFF);  // Fragment offset middle byte
                buffer[p++] = (byte)(offset & 0xFF);         // Fragment offset low byte
                buffer[p++] = (byte)type;                    // Type
                buffer[p++] = (byte)q;                       // Q (255 = use tables from stream)
                buffer[p++] = widthBlocks;                   // Width in 8-pixel blocks
                buffer[p++] = heightBlocks;                  // Height in 8-pixel blocks

                // Quantization tables header (only in first packet)
                if (offset == 0 && nbQTables > 0)
                {
                    buffer[p++] = 0; // MBZ
                    buffer[p++] = 0; // Precision (0 = 8-bit)
                    buffer[p++] = (byte)((64 * nbQTables >> 8) & 0xFF); // Length high byte
                    buffer[p++] = (byte)(64 * nbQTables & 0xFF);        // Length low byte

                    // Copy quantization tables
                    foreach (var table in quantizationTables)
                    {
                        table.AsSpan().CopyTo(buffer.AsSpan(p));
                        p += 64;
                    }
                }

                // Copy scan data
                scanData.Slice(offset, payloadSize).CopyTo(buffer.AsSpan(p));

                emit(buffer.AsSpan(0, totalSize));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += payloadSize;
        }
    }

    private static bool ParseJpeg(
        ReadOnlySpan<byte> jpegData,
        out List<byte[]> quantizationTables,
        out int scanDataOffset,
        out int width,
        out int height)
    {
        quantizationTables = new List<byte[]>();
        scanDataOffset = -1;
        width = 0;
        height = 0;

        if (jpegData.Length < 2 || jpegData[0] != 0xFF || jpegData[1] != SOI)
            return false;

        // Skip JFIF header (20 bytes) if present
        var offset = JFIFHeaderSize;

        // Parse JPEG markers
        while (offset < jpegData.Length - 1)
        {
            if (jpegData[offset] != 0xFF)
            {
                offset++;
                continue;
            }

            var marker = jpegData[offset + 1];

            if (marker == DQT)
            {
                // Quantization table
                if (offset + 4 >= jpegData.Length)
                    return false;

                if ((jpegData[offset + 4] & 0xF0) != 0)
                    return false; // Only 8-bit precision supported

                var tables = ((jpegData[offset + 2] << 8) | jpegData[offset + 3]) / 65;
                if (offset + 5 + tables * 65 > jpegData.Length)
                    return false;

                for (var i = 0; i < tables; i++)
                {
                    var table = new byte[64];
                    jpegData.Slice(offset + 5 + i * 65, 64).CopyTo(table);
                    quantizationTables.Add(table);
                }

                offset += tables << 6; // Skip to next marker
            }
            else if (marker == SOF0)
            {
                // Start of Frame - extract dimensions
                if (offset + 9 >= jpegData.Length)
                    return false;

                height = (jpegData[offset + 5] << 8) | jpegData[offset + 6];
                width = (jpegData[offset + 7] << 8) | jpegData[offset + 8];
                offset += 16; // Skip SOF0
            }
            else if (marker == SOS)
            {
                // Start of Scan - scan data follows
                if (offset + 4 >= jpegData.Length)
                    return false;

                var sosLength = (jpegData[offset + 2] << 8) | jpegData[offset + 3];
                scanDataOffset = offset + 2 + sosLength;
                return true;
            }
            else
            {
                // Skip other markers
                if (offset + 3 >= jpegData.Length)
                    break;

                var sectionLength = (jpegData[offset + 2] << 8) | jpegData[offset + 3];
                offset += 2 + sectionLength;
            }
        }

        return false;
    }
}
