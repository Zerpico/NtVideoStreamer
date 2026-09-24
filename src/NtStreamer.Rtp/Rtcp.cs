using System.Buffers.Binary;

namespace NtStreamer.Rtp;

/// <summary>
/// Минимальный RTCP (RFC 3550): построение Sender Report (SR) для A/V-синхронизации
/// и разбор входящих Receiver Report (RR) / SR для статистики и keep-alive.
///
/// SR несёт пару "NTP-время <-> RTP-timestamp". Клиент, получив SR по видео и по аудио,
/// сводит оба потока на общие стенные часы (NTP) -> корректная синхронизация губ.
/// </summary>
public static class Rtcp
{
    public const byte PtSenderReport = 200;   // SR
    public const byte PtReceiverReport = 201; // RR

    /// <summary> Размер SR без report-блоков: заголовок(4) + SSRC(4) + sender info(20) </summary>
    public const int SenderReportSize = 28;

    private static readonly DateTime NtpEpoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>UTC-время -> 64-битная NTP-метка (старшие 32 бита - секунды, младшие - доля секунды)</summary>
    public static ulong ToNtpTimestamp(DateTime utc)
    {
        double seconds = (utc.ToUniversalTime() - NtpEpoch).TotalSeconds;
        if (seconds < 0)
            seconds = 0;
        uint sec = (uint)seconds;
        uint frac = (uint)((seconds - sec) * 4294967296.0); // *2^32
        return ((ulong)sec << 32) | frac;
    }

    /// <summary>
    /// Записать RTCP Sender Report (без report-блоков) в <paramref name="dst"/>.
    /// Возвращает число записанных байт (<see cref="SenderReportSize"/>).
    /// </summary>
    public static int WriteSenderReport(
        Span<byte> dst, uint ssrc, ulong ntp, uint rtpTimestamp, uint packetCount, uint octetCount)
    {
        if (dst.Length < SenderReportSize)
            throw new ArgumentException("Destination too small for SR", nameof(dst));

        dst[0] = 0x80;             // V=2, P=0, RC=0
        dst[1] = PtSenderReport;   // PT=200
        BinaryPrimitives.WriteUInt16BigEndian(dst.Slice(2), 6); // length в 32-бит словах - 1 (28/4-1=6)
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(4), ssrc);
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(8), (uint)(ntp >> 32));   // NTP сек
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(12), (uint)(ntp & 0xFFFFFFFF)); // NTP доля
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(16), rtpTimestamp);
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(20), packetCount);
        BinaryPrimitives.WriteUInt32BigEndian(dst.Slice(24), octetCount);
        return SenderReportSize;
    }

    /// <summary>Один report-блок из RR/SR (статистика приёма у клиента по нашему потоку).</summary>
    public readonly struct ReportBlock
    {
        public readonly byte PacketType;     // 200 (SR) или 201 (RR) - из какого пакета блок
        public readonly uint ReporterSsrc;   // SSRC отправителя отчёта (клиента)
        public readonly uint SourceSsrc;     // SSRC потока, о котором отчёт (наш SSRC)
        public readonly byte FractionLost;   // доля потерь с прошлого отчёта (0..255 = 0..100%)
        public readonly int CumulativeLost;  // суммарно потеряно пакетов
        public readonly uint Jitter;         // межпакетный джиттер (в единицах clock rate)

        public ReportBlock(byte pt, uint reporter, uint source, byte fractionLost, int cumulativeLost, uint jitter)
        {
            PacketType = pt;
            ReporterSsrc = reporter;
            SourceSsrc = source;
            FractionLost = fractionLost;
            CumulativeLost = cumulativeLost;
            Jitter = jitter;
        }
    }

    /// <summary>
    /// Разобрать compound RTCP-пакет (несколько RTCP подряд) и вернуть report-блоки из RR/SR.
    /// Прочие типы (SDES/BYE/APP) пропускаются. Ошибки формата - мягко игнорируются.
    /// </summary>
    public static List<ReportBlock> ParseReports(ReadOnlySpan<byte> data)
    {
        var result = new List<ReportBlock>();
        int offset = 0;

        while (offset + 4 <= data.Length)
        {
            byte b0 = data[offset];
            byte version = (byte)((b0 >> 6) & 0x03);
            byte rc = (byte)(b0 & 0x1F); // report count
            byte pt = data[offset + 1];
            int lengthWords = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset + 2));
            int packetBytes = (lengthWords + 1) * 4;

            if (version != 2 || packetBytes <= 0 || offset + packetBytes > data.Length)
                break; // битый/неполный - выходим

            // Смещение первого report-блока: после общего заголовка(4) + SSRC отправителя(4),
            // а для SR ещё + sender info(20).
            int blocksOffset = offset + 8 + (pt == PtSenderReport ? 20 : 0);

            if (pt == PtReceiverReport || pt == PtSenderReport)
            {
                uint reporter = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset + 4));
                for (int i = 0; i < rc; i++)
                {
                    int bo = blocksOffset + i * 24;
                    if (bo + 24 > offset + packetBytes)
                        break;

                    uint sourceSsrc = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(bo));
                    byte fractionLost = data[bo + 4];
                    int cumulativeLost = (data[bo + 5] << 16) | (data[bo + 6] << 8) | data[bo + 7];
                    uint jitter = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(bo + 12));
                    result.Add(new ReportBlock(pt, reporter, sourceSsrc, fractionLost, cumulativeLost, jitter));
                }
            }

            offset += packetBytes;
        }

        return result;
    }
}
