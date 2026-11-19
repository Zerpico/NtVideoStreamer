using System.Buffers;
using System.Collections.Generic;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Bitstream;

namespace NtStreamer.Rtp;

/// <summary>
/// Пакетизация H.264 access-unit'а в RTP согласно RFC 6184.
///
/// Режимы упаковки:
///   * Single NAL Unit - если NALU помещается в <see cref="RtpPacketizer.MaxPayloadSize"/>.
///   * FU-A (тип 28)    - если NALU больше; режется на фрагменты.
///
/// Aggregation (STAP-A) сознательно не используем: реализация проще, а оверхед на пару
/// SPS+PPS перед IDR пренебрежимо мал. Перед первым keyframe (один раз на подписчика)
/// инжектит SPS/PPS из <see cref="MediaTrack.ParameterSets"/>, если их нет inband.
/// Marker-бит ставится на ПОСЛЕДНЕМ RTP-пакете последнего NALU access-unit'а.
/// </summary>
public sealed class H264RtpPacketizer : RtpPacketizer
{
    private const int NalUnitTypeMask = 0x1F;
    private const int NalUnitRefIdcMask = 0xE0;

    private const int NalUnitTypeSps = 7;
    private const int NalUnitTypePps = 8;
    private const int NalUnitTypeFuA = 28;

    private readonly IReadOnlyList<byte[]> _parameterSets;
    private bool _parameterSetsSent;

    public H264RtpPacketizer(MediaTrack track, byte payloadType, int maxPayloadSize = 1400)
        : base(payloadType, maxPayloadSize)
    {
        ArgumentNullException.ThrowIfNull(track);
        _parameterSets = track.ParameterSets;
    }

    protected override void PacketizeCore(
        ReadOnlyMemory<byte> accessUnit,
        bool isKeyFrame,
        uint rtpTimestamp,
        RtpStreamState state,
        EmitDelegate emit)
    {
        var nalus = NalUnitReader.ExtractNalus(accessUnit);

        // Перед первым keyframe добавим SPS/PPS из трека, если их нет inband.
        if (!_parameterSetsSent && isKeyFrame)
        {
            bool hasSps = false, hasPps = false;
            foreach (var n in nalus)
            {
                if (n.IsEmpty) continue;
                int t = n.Span[0] & NalUnitTypeMask;
                if (t == NalUnitTypeSps) hasSps = true;
                else if (t == NalUnitTypePps) hasPps = true;
            }

            var injected = new List<ReadOnlyMemory<byte>>(nalus.Count + _parameterSets.Count);
            foreach (var ps in _parameterSets)
            {
                if (ps.Length == 0)
                    continue;

                int type = ps[0] & NalUnitTypeMask;
                if ((type == NalUnitTypeSps && hasSps) || (type == NalUnitTypePps && hasPps))
                    continue;

                injected.Add(ps.AsMemory());
            }

            injected.AddRange(nalus);
            nalus = injected;

            _parameterSetsSent = true;
        }

        if (nalus.Count == 0) return;

        // Индекс последнего НЕ-пустого NALU - для marker-бита.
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
            PacketizeOne(nalu.Span, state, rtpTimestamp, isLastInAu: i == lastIdx, emit);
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
                ssrc: state.Ssrc);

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
        // FU header    = [S|E|R|Type5] - S на первом, E на последнем фрагменте, R=0.
        byte naluHeader = nalu[0];
        byte fuIndicator = (byte)((naluHeader & NalUnitRefIdcMask) | NalUnitTypeFuA);
        byte naluType = (byte)(naluHeader & NalUnitTypeMask);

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
                    ssrc: state.Ssrc);

                buffer[RtpHeader.HeaderSize] = fuIndicator;

                byte fuHeader = naluType;
                if (isFirst) fuHeader |= 0x80;        // S-bit
                if (isLastFragment) fuHeader |= 0x40;  // E-bit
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
