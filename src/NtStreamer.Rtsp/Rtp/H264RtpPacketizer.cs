using System;
using System.Buffers;
using System.Collections.Generic;

namespace NtStreamer.Rtsp.Rtp;

/// <summary>
/// Пакетизация H.264 access-unit'а в один или несколько RTP-пакетов
/// согласно RFC 6184 (RTP Payload Format for H.264 Video).
///
/// Поддерживаем два режима упаковки:
///   * Single NAL Unit  — если NALU помещается в <see cref="MaxPayloadSize"/>.
///   * FU-A (тип 28)    — если NALU больше; режется на фрагменты.
///
/// Aggregation (STAP-A) сознательно НЕ используем: реализация проще,
/// а оверхед на парные SPS+PPS (которые перед I-frame пойдут отдельными
/// маленькими пакетами) пренебрежимо мал.
///
/// Поведение:
///   * Принимает access-unit как массив NALU (без стартовых кодов и без length-префиксов).
///   * Перед каждым NALU вызывает <see cref="EmitDelegate"/> с готовым RTP-пакетом
///     (заголовок + payload в одном буфере).
///   * Marker-бит выставляется на ПОСЛЕДНЕМ RTP-пакете последнего NALU AU —
///     это сигнал декодеру "конец кадра".
///   * Sequence number и timestamp инкрементятся внешним кодом (см. RtpStreamState).
///
/// Память:
///   * Каждый пакет выделяется из <see cref="ArrayPool{T}"/> и возвращается обратно
///     после того, как <see cref="EmitDelegate"/> завершит синхронную запись.
/// </summary>
public sealed class H264RtpPacketizer
{
    /// <summary>
    /// Делегат отправки одного готового RTP-пакета.
    /// Реализация ДОЛЖНА завершить использование <paramref name="packet"/> до возврата
    /// (например, синхронно записать в сокет или скопировать).
    /// </summary>
    public delegate void EmitDelegate(ReadOnlySpan<byte> packet);

    /// <summary>
    /// Максимальный размер RTP payload (без 12-байтового RTP-заголовка).
    /// Для TCP-interleaved безопасно ставить ~1400, чтобы не упереться в MTU
    /// у промежуточных HTTP-прокси (хотя для interleaved это не так критично,
    /// держим консервативно).
    /// </summary>
    public int MaxPayloadSize { get; }

    public byte PayloadType { get; }
    public uint Ssrc { get; }

    public H264RtpPacketizer(byte payloadType, uint ssrc, int maxPayloadSize = 1400)
    {
        if (maxPayloadSize <= RtpHeader.HeaderSize + 2)
            throw new ArgumentOutOfRangeException(nameof(maxPayloadSize));

        PayloadType = payloadType;
        Ssrc = ssrc;
        MaxPayloadSize = maxPayloadSize;
    }

    /// <summary>
    /// Запакетировать один access-unit (последовательность NALU) в RTP-пакеты и
    /// для каждого вызвать <paramref name="emit"/>.
    /// </summary>
    /// <param name="nalus">
    /// NALU access-unit'а в порядке следования (без стартовых кодов / без length-префиксов).
    /// Может включать SPS/PPS, если их нужно отправить вместе с IDR.
    /// </param>
    /// <param name="state">Состояние RTP-потока: seq/ts/счётчики.</param>
    /// <param name="rtpTimestamp">Единый RTP timestamp для всех пакетов этого AU.</param>
    /// <param name="emit">Куда отправлять готовые пакеты.</param>
    public void Packetize(
        IReadOnlyList<ReadOnlyMemory<byte>> nalus,
        RtpStreamState state,
        uint rtpTimestamp,
        EmitDelegate emit)
    {
        if (nalus == null || nalus.Count == 0) return;

        // Определим индекс последнего НЕ-пустого NALU, чтобы корректно
        // поставить marker-бит на последнем RTP-пакете.
        int lastIdx = -1;
        for (int i = nalus.Count - 1; i >= 0; i--)
        {
            if (!nalus[i].IsEmpty) { lastIdx = i; break; }
        }
        if (lastIdx < 0) return;

        for (int i = 0; i < nalus.Count; i++)
        {
            var nalu = nalus[i];
            if (nalu.IsEmpty) continue;

            bool isLast = (i == lastIdx);
            PacketizeOne(nalu.Span, state, rtpTimestamp, isLast, emit);
        }
    }

    private void PacketizeOne(
        ReadOnlySpan<byte> nalu,
        RtpStreamState state,
        uint rtpTimestamp,
        bool isLastInAu,
        EmitDelegate emit)
    {
        // Single NAL Unit packet.
        if (nalu.Length + RtpHeader.HeaderSize <= MaxPayloadSize)
        {
            EmitSingle(nalu, state, rtpTimestamp, isLastInAu, emit);
            return;
        }

        // FU-A фрагментация.
        EmitFuA(nalu, state, rtpTimestamp, isLastInAu, emit);
    }

    private void EmitSingle(
        ReadOnlySpan<byte> nalu,
        RtpStreamState state,
        uint rtpTimestamp,
        bool isLastInAu,
        EmitDelegate emit)
    {
        int size = RtpHeader.HeaderSize + nalu.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            RtpHeader.Write(
                buffer.AsSpan(0, RtpHeader.HeaderSize),
                PayloadType,
                marker: isLastInAu,
                sequenceNumber: state.NextSequence(),
                timestamp: rtpTimestamp,
                ssrc: Ssrc);

            nalu.CopyTo(buffer.AsSpan(RtpHeader.HeaderSize));
            emit(buffer.AsSpan(0, size));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void EmitFuA(
        ReadOnlySpan<byte> nalu,
        RtpStreamState state,
        uint rtpTimestamp,
        bool isLastInAu,
        EmitDelegate emit)
    {
        // FU indicator = (NAL header & 0xE0) | 28
        // FU header    = [S|E|R|Type5] — S на первом, E на последнем фрагменте, R=0, Type=исходный NALU type
        byte naluHeader = nalu[0];
        byte fuIndicator = (byte)((naluHeader & 0xE0) | 28);
        byte naluType = (byte)(naluHeader & 0x1F);

        var payload = nalu.Slice(1); // NALU без 1-байтового заголовка
        int maxFragment = MaxPayloadSize - RtpHeader.HeaderSize - 2; // 2 байта FU indicator+header

        int offset = 0;
        while (offset < payload.Length)
        {
            int fragLen = Math.Min(maxFragment, payload.Length - offset);
            bool isFirst = (offset == 0);
            bool isLastFragment = (offset + fragLen == payload.Length);

            int size = RtpHeader.HeaderSize + 2 + fragLen;
            var buffer = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                RtpHeader.Write(
                    buffer.AsSpan(0, RtpHeader.HeaderSize),
                    PayloadType,
                    marker: isLastInAu && isLastFragment,
                    sequenceNumber: state.NextSequence(),
                    timestamp: rtpTimestamp,
                    ssrc: Ssrc);

                buffer[RtpHeader.HeaderSize] = fuIndicator;

                byte fuHeader = naluType;
                if (isFirst) fuHeader |= 0x80;       // S-bit
                if (isLastFragment) fuHeader |= 0x40; // E-bit
                buffer[RtpHeader.HeaderSize + 1] = fuHeader;

                payload.Slice(offset, fragLen).CopyTo(buffer.AsSpan(RtpHeader.HeaderSize + 2));
                emit(buffer.AsSpan(0, size));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            offset += fragLen;
        }
    }
}
