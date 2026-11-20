using System.Buffers;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Bitstream;

namespace NtStreamer.Rtp;

/// <summary>
/// Пакетизация H.265 (HEVC) access-unit'а в RTP согласно RFC 7798.
///
/// Режимы упаковки:
///   * Single NAL Unit - 2-байтовый NAL-заголовок HEVC отправляется как есть.
///   * FU (тип 49)     - фрагментация больших NALU.
///
/// Отличия от H.264:
///   * NAL-заголовок HEVC 2 байта: byte0 = F(1)|Type(6)|LayerId_hi(1); тип = (byte0 >> 1) & 0x3F.
///   * FU-пакет начинается с 3-байтового заголовка: PayloadHdr(2, Type=49) + FU header(1: S|E|Type6).
///
/// Перед первым keyframe инжектит VPS/SPS/PPS из <see cref="H265Track"/>, если их нет inband.
/// </summary>
public sealed class H265RtpPacketizer : RtpPacketizer
{
    private const int HevcNalHeaderSize = 2;
    private const int NalUnitTypeShift = 1;
    private const int NalUnitTypeMask = 0x3F;

    private const int NalUnitTypeVps = 32;
    private const int NalUnitTypeSps = 33;
    private const int NalUnitTypePps = 34;

    private const int FuType = 49;
    private const int FuPayloadHeaderSize = 3; // PayloadHdr(2) + FU header(1)

    private readonly IReadOnlyList<byte[]> _parameterSets;
    private bool _parameterSetsSent;

    public H265RtpPacketizer(MediaTrack track, byte payloadType, int maxPayloadSize = 1400)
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
        // Разбиение на NALU (по start-code / length-префиксам) одинаково для H.264/H.265.
        var nalus = NalUnitReader.ExtractNalus(accessUnit);

        // Перед первым keyframe добавим VPS/SPS/PPS из трека, если их нет inband.
        if (!_parameterSetsSent && isKeyFrame)
        {
            bool hasVps = false, hasSps = false, hasPps = false;
            foreach (var n in nalus)
            {
                if (n.Length < HevcNalHeaderSize)
                    continue;
                int t = (n.Span[0] >> NalUnitTypeShift) & NalUnitTypeMask;
                if (t == NalUnitTypeVps)
                    hasVps = true;
                else if (t == NalUnitTypeSps)
                    hasSps = true;
                else if (t == NalUnitTypePps)
                    hasPps = true;
            }

            var injected = new List<ReadOnlyMemory<byte>>(nalus.Count + _parameterSets.Count);
            foreach (var ps in _parameterSets)
            {
                if (ps.Length < HevcNalHeaderSize)
                    continue;

                int type = (ps[0] >> NalUnitTypeShift) & NalUnitTypeMask;
                if ((type == NalUnitTypeVps && hasVps) ||
                    (type == NalUnitTypeSps && hasSps) ||
                    (type == NalUnitTypePps && hasPps))
                    continue;

                injected.Add(ps.AsMemory());
            }

            injected.AddRange(nalus);
            nalus = injected;

            _parameterSetsSent = true;
        }

        if (nalus.Count == 0)
            return;

        // Индекс последнего годного NALU - для marker-бита.
        int lastIdx = -1;
        for (int i = nalus.Count - 1; i >= 0; i--)
        {
            if (nalus[i].Length >= HevcNalHeaderSize)
            { lastIdx = i; break; }
        }
        if (lastIdx < 0)
            return;

        for (int i = 0; i < nalus.Count; i++)
        {
            var nalu = nalus[i];
            if (nalu.Length < HevcNalHeaderSize)
                continue;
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
        if (nalu.Length + RtpHeader.HeaderSize <= MaxPayloadSize)
        {
            EmitSingle(nalu, state, rtpTimestamp, isLastInAu, emit);
            return;
        }

        EmitFu(nalu, state, rtpTimestamp, isLastInAu, emit);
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

            // Весь NALU (включая 2-байтовый заголовок HEVC) копируется как есть.
            nalu.CopyTo(buffer.AsSpan(RtpHeader.HeaderSize));
            emit(buffer.AsSpan(0, size));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void EmitFu(
        ReadOnlySpan<byte> nalu,
        RtpStreamState state,
        uint rtpTimestamp,
        bool isLastInAu,
        EmitDelegate emit)
    {
        byte naluByte0 = nalu[0];
        byte naluByte1 = nalu[1];
        byte naluType = (byte)((naluByte0 >> NalUnitTypeShift) & NalUnitTypeMask);

        // PayloadHdr (2 байта): сохраняем F-бит и старший бит LayerId оригинала,
        // подменяем поле Type на 49 (FU).
        byte payloadHdr0 = (byte)((naluByte0 & 0x81) | (FuType << 1));
        byte payloadHdr1 = naluByte1;

        var payload = nalu.Slice(HevcNalHeaderSize); // данные без 2-байтового NAL-заголовка
        int maxFragment = MaxPayloadSize - RtpHeader.HeaderSize - FuPayloadHeaderSize;

        int offset = 0;
        while (offset < payload.Length)
        {
            int fragLen = Math.Min(maxFragment, payload.Length - offset);
            bool isFirst = (offset == 0);
            bool isLastFragment = (offset + fragLen == payload.Length);

            int size = RtpHeader.HeaderSize + FuPayloadHeaderSize + fragLen;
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

                buffer[RtpHeader.HeaderSize] = payloadHdr0;
                buffer[RtpHeader.HeaderSize + 1] = payloadHdr1;

                // FU header: [S(1)|E(1)|Type(6)]
                byte fuHeader = naluType;
                if (isFirst)
                    fuHeader |= 0x80;        // S-bit
                if (isLastFragment)
                    fuHeader |= 0x40;  // E-bit
                buffer[RtpHeader.HeaderSize + 2] = fuHeader;

                payload.Slice(offset, fragLen).CopyTo(buffer.AsSpan(RtpHeader.HeaderSize + FuPayloadHeaderSize));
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
