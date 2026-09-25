using System;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Парсер JPEG-фрейма для RTP/JPEG.
/// Извлекает SOF0, DQT, DRI, SOS и определяет, где начинается scan-data.
/// </summary>
public static class MjpegFrameParser
{
    private const byte TEM = 0x01;

    private const byte SOF0 = 0xC0;
    private const byte DHT = 0xC4;

    private const byte RST0 = 0xD0;
    private const byte RST7 = 0xD7;
    private const byte SOI = 0xD8;
    private const byte EOI = 0xD9;
    private const byte SOS = 0xDA;
    private const byte DQT = 0xDB;
    private const byte DRI = 0xDD;

    public static bool TryParse(ReadOnlySpan<byte> data, out MjpegFrameInfo? info)
    {
        info = null;
        if (data.Length < 4)
            return false;

        int pos = 0;
        if (data[0] == 0xFF && data[1] == SOI)
            pos = 2;

        byte rtpType = 0;
        byte widthInBlocks = 0, heightInBlocks = 0;
        ushort restartInterval = 0;
        bool hasRestartInterval = false;
        bool foundSof0 = false, foundSos = false;
        int scanOffset = 0;
        var qtables = new List<byte[]>(4);

        while (pos + 2 <= data.Length)
        {
            if (data[pos] != 0xFF)
            { pos++; continue; }

            byte marker = data[pos + 1];
            if (marker == 0xFF)
            { pos++; continue; }
            if (marker == 0x00 || marker == TEM || marker == SOI)
            { pos += 2; continue; }
            if (marker == EOI)
                break;
            if (marker >= RST0 && marker <= RST7)
            { pos += 2; continue; }

            if (marker == SOS)
            {
                if (pos + 4 > data.Length)
                    return false;
                int sosLen = ReadBe16(data.Slice(pos + 2));
                if (sosLen < 2)
                    return false;
                scanOffset = pos + 2 + sosLen;
                foundSos = true;
                break;
            }

            // Все остальные маркеры должны иметь length
            if (pos + 4 > data.Length)
                return false;
            int segLen = ReadBe16(data.Slice(pos + 2));

            // Максимальная разумная длина заголовочного сегмента JPEG - 64KB (DHT ~600 байт,
            // DQT ~300, APPn ~64KB). Если длина больше оставшихся данных - битый маркер.
            if (segLen < 2 || pos + 2 + segLen > data.Length)
            {
                // Попытка восстановления: ищем следующий маркер 0xFF XX
                bool recovered = false;
                for (int search = pos + 2; search < data.Length - 1; search++)
                {
                    if (data[search] == 0xFF && data[search + 1] != 0x00 &&
                        data[search + 1] != 0xFF && data[search + 1] >= 0xC0)
                    {
                        pos = search;
                        recovered = true;
                        break;
                    }
                }
                if (!recovered)
                    return false;
                continue;
            }

            int segEnd = pos + 2 + segLen;
            int payloadStart = pos + 4;
            int payloadLen = segLen - 2;

            switch (marker)
            {
                case DQT:
                    if (!ParseDqt(data, payloadStart, payloadLen, qtables))
                        return false;
                    break;

                case SOF0:
                    if (!ParseSof0(data, pos, ref widthInBlocks, ref heightInBlocks, ref rtpType))
                        return false;
                    foundSof0 = true;
                    break;

                case DRI:
                    if (payloadLen >= 2)
                    {
                        restartInterval = ReadBe16(data.Slice(payloadStart));
                        hasRestartInterval = true;
                    }
                    break;

                case DHT:
                    // Безопасный пропуск DHT: segLen уже проверен выше, просто прыгаем дальше.
                    // Строгая валидация стандартных таблиц здесь не делается.
                    break;
            }

            pos = segEnd;
        }

        if (!foundSos || !foundSof0 || qtables.Count == 0)
            return false;

        if (hasRestartInterval)
            rtpType |= 0x40;

        int scanEnd = data.Length;
        for (int i = data.Length - 2; i >= scanOffset; i--)
        {
            if (data[i] == 0xFF && data[i + 1] == EOI)
            {
                scanEnd = i;
                break;
            }
        }

        int scanDataLength = scanEnd - scanOffset;
        if (scanDataLength <= 0)
            return false;

        info = new MjpegFrameInfo(
            rtpType, widthInBlocks, heightInBlocks,
            restartInterval, qtables.ToArray(),
            scanOffset, scanDataLength);

        return true;
    }

    private static bool ParseDqt(ReadOnlySpan<byte> data, int payloadStart, int payloadLength, List<byte[]> qtables)
    {
        int tableCount = payloadLength / 65;
        for (int t = 0; t < tableCount; t++)
        {
            int tableStart = payloadStart + t * 65;
            if (tableStart + 65 > data.Length)
                return false;
            byte precisionAndId = data[tableStart];
            int precision = precisionAndId >> 4;
            if (precision != 0)
                return false; // Только 8-bit
            qtables.Add(data.Slice(tableStart + 1, 64).ToArray());
        }
        return true;
    }

    private static bool ParseSof0(
        ReadOnlySpan<byte> data,
        int markerPos,
        ref byte widthInBlocks,
        ref byte heightInBlocks,
        ref byte rtpType)
    {
        // SOF0 payload: +4 precision, +5..6 height, +7..8 width, +9 component count, далее
        // по 3 байта на компонент (id, sampling, qtable). Нужно минимум 19 байт от маркера.
        if (markerPos + 19 > data.Length)
            return false;

        int segmentLength = ReadBe16(data.Slice(markerPos + 2));
        if (segmentLength < 17)
            return false;

        byte precision = data[markerPos + 4];
        if (precision != 8)
            return false;

        int height = ReadBe16(data.Slice(markerPos + 5));
        int width = ReadBe16(data.Slice(markerPos + 7));

        byte components = data[markerPos + 9];
        if (components != 3)
            return false;

        byte ySampling = data[markerPos + 11];
        byte comp2Sampling = data[markerPos + 14];
        byte comp3Sampling = data[markerPos + 17];

        // 0x11 = 1x1 chroma blocks (как в оригинале ZLMediaKit).
        if (comp2Sampling != 0x11 || comp3Sampling != 0x11)
            return false;

        int widthBlocks = (width + 7) / 8;
        int heightBlocks = (height + 7) / 8;

        if (widthBlocks < 1 || widthBlocks > 255 ||
            heightBlocks < 1 || heightBlocks > 255)
        {
            return false;
        }

        widthInBlocks = (byte)widthBlocks;
        heightInBlocks = (byte)heightBlocks;

        // В ZLMediaKit type приходит из frame->pixType(); выводим из вертикального
        // субсэмплинга Y-компонента: vSample == 2 -> типично 4:2:0 -> RTP/JPEG type 1;
        // vSample == 1 -> типично 4:2:2 -> RTP/JPEG type 0.
        byte yVSample = (byte)(ySampling & 0x0F);
        rtpType = yVSample == 2 ? (byte)1 : (byte)0;

        return true;
    }

    private static ushort ReadBe16(ReadOnlySpan<byte> span)
    {
        return (ushort)((span[0] << 8) | span[1]);
    }
}