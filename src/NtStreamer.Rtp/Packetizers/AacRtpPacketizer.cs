using System;
using System.Buffers;

namespace NtStreamer.Rtp;

/// <summary>
/// Пакетизация AAC access-unit'а в RTP согласно RFC 3640, режим <c>AAC-hbr</c>.
///
/// Формат payload'а (SDP: <c>mode=AAC-hbr;sizelength=13;indexlength=3;indexdeltalength=3</c>):
/// <code>
/// | RTP header (12) | AU-headers-length (2) | AU-header (2) | AAC access-unit (N) |
/// </code>
/// AU-headers-length = 16 бит (один AU-header). AU-header = AU-size(13 бит, размер
/// полного AU в октетах) | AU-Index(3 бита = 0). Агрегацию нескольких AU не делаем.
///
/// Фрагментация поддержана (marker — только на последнем фрагменте AU).
/// Реализация повторяет логику simple-media-server (RtpEncodeAac.cpp).
/// </summary>
public sealed class AacRtpPacketizer : RtpPacketizer
{
    /// <summary>2 байта AU-headers-length + 2 байта одного AU-header.</summary>
    private const int AuHeaderSectionSize = 4;

    public AacRtpPacketizer(byte payloadType, int maxPayloadSize = 1400)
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
        // AU-size в AU-header'е — размер ПОЛНОГО access-unit'а в октетах (13 бит).
        int auSize = accessUnit.Length;
        int maxChunk = MaxPayloadSize - RtpHeader.HeaderSize - AuHeaderSectionSize;

        var span = accessUnit.Span;
        int offset = 0;
        while (offset < span.Length)
        {
            int chunk = Math.Min(maxChunk, span.Length - offset);
            bool isLast = (offset + chunk == span.Length);
            EmitOne(span.Slice(offset, chunk), auSize, isLast, state, rtpTimestamp, emit);
            offset += chunk;
        }
    }

    private void EmitOne(
        ReadOnlySpan<byte> chunk,
        int auSize,
        bool isLast,
        RtpStreamState state,
        uint rtpTimestamp,
        EmitDelegate emit)
    {
        int size = RtpHeader.HeaderSize + AuHeaderSectionSize + chunk.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            RtpHeader.Write(
                buffer.AsSpan(0, RtpHeader.HeaderSize),
                PayloadType,
                marker: isLast,
                sequenceNumber: state.NextSequence(),
                timestamp: rtpTimestamp,
                ssrc: state.Ssrc);

            int p = RtpHeader.HeaderSize;
            // AU-headers-length = 16 бит (один 16-битный AU-header).
            buffer[p] = 0x00;
            buffer[p + 1] = 0x10;
            // AU-header: 13 бит AU-size (старшие), 3 бита AU-Index = 0 (младшие).
            buffer[p + 2] = (byte)((auSize >> 5) & 0xFF);
            buffer[p + 3] = (byte)((auSize & 0x1F) << 3);

            chunk.CopyTo(buffer.AsSpan(p + AuHeaderSectionSize));
            emit(buffer.AsSpan(0, size));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
