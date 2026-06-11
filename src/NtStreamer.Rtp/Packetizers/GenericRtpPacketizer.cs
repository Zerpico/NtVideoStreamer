using System;
using System.Buffers;

namespace NtStreamer.Rtp;

/// <summary>
/// Универсальная заглушка: один RTP-пакет на access-unit, без фрагментации и без
/// payload-специфичных заголовков (marker = true). Применяется фабрикой
/// <see cref="RtpPacketizer.Create"/> для кодеков, у которых ещё нет своего
/// RFC-корректного пакетизатора.
///
/// ВНИМАНИЕ: подходит только для мелких payload'ов, которые гарантированно влезают
/// в один RTP-пакет. Не использовать для боевых видео-кодеков.
/// </summary>
public sealed class GenericRtpPacketizer : RtpPacketizer
{
    public GenericRtpPacketizer(byte payloadType, int maxPayloadSize = 1400)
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
        int size = RtpHeader.HeaderSize + data.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            RtpHeader.Write(
                buffer.AsSpan(0, RtpHeader.HeaderSize),
                PayloadType,
                marker: true,
                sequenceNumber: state.NextSequence(),
                timestamp: rtpTimestamp,
                ssrc: state.Ssrc);

            data.CopyTo(buffer.AsSpan(RtpHeader.HeaderSize));
            emit(buffer.AsSpan(0, size));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
