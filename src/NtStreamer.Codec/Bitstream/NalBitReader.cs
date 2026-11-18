using System;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Общие примитивы чтения битов из RBSP: Exp-Golomb (ue/se), фиксированные битовые поля (u(n))
/// и удаление emulation-prevention байтов (0x03). Используется парсерами H.264 и H.265 SPS.
/// </summary>
internal static class NalBitReader
{
    /// <summary>Декодирование Exponential Golomb без знака (ue(v)) </summary>
    public static uint Ue(ReadOnlySpan<byte> buffer, uint nLen, ref uint nStartBit)
    {
        if (nStartBit >= nLen * 8)
            return 0;

        uint nZeroNum = 0;
        while (nStartBit < nLen * 8)
        {
            if ((buffer[(int)(nStartBit / 8)] & (0x80 >> (int)(nStartBit % 8))) != 0)
                break;
            nZeroNum++;
            nStartBit++;
        }

        if (nZeroNum > 31)
        {
            nStartBit = nLen * 8;
            return 0;
        }

        nStartBit++;

        ulong dwRet = 0;
        for (uint i = 0; i < nZeroNum; i++)
        {
            if (nStartBit >= nLen * 8)
                break;
            dwRet <<= 1;
            if ((buffer[(int)(nStartBit / 8)] & (0x80 >> (int)(nStartBit % 8))) != 0)
                dwRet += 1;
            nStartBit++;
        }

        return (uint)(((1UL << (int)nZeroNum) - 1UL) + dwRet);
    }

    /// <summary>Декодирование Exponential Golomb со знаком (se(v)) </summary>
    public static int Se(ReadOnlySpan<byte> buffer, uint nLen, ref uint nStartBit)
    {
        uint ueVal = Ue(buffer, nLen, ref nStartBit);
        int nValue = (int)Math.Ceiling(ueVal / 2.0);
        if (ueVal % 2 == 0)
            nValue = -nValue;
        return nValue;
    }

    /// <summary>Чтение фиксированного количества бит (u(n)) </summary>
    public static uint U(uint bitCount, ReadOnlySpan<byte> buffer, uint nLen, ref uint nStartBit)
    {
        uint dwRet = 0;
        uint lenInBits = nLen * 8;
        for (uint i = 0; i < bitCount; i++)
        {
            if (nStartBit >= lenInBits)
                break;
            dwRet <<= 1;
            if ((buffer[(int)(nStartBit / 8)] & (0x80 >> (int)(nStartBit % 8))) != 0)
                dwRet += 1;
            nStartBit++;
        }
        return dwRet;
    }

    /// <summary>Удаление emulation-prevention байтов (0x03) из последовательности 0x000003 -> 0x0000 </summary>
    public static void DeEmulationPrevention(ref Span<byte> buffer, ref uint bufferSize)
    {
        int i;
        int j;
        uint tmpBufSize = bufferSize;

        // Меньше трёх байт - искать 0x000003 нечего;
        if (tmpBufSize < 3)
            return;

        for (i = 0; i < tmpBufSize - 2; i++)
        {
            // Проверка на 0x000003
            if (buffer[i] == 0x00 && buffer[i + 1] == 0x00 && buffer[i + 2] == 0x03)
            {
                // Удаляем 0x03
                for (j = i + 2; j < tmpBufSize - 1; j++)
                    buffer[j] = buffer[j + 1];

                bufferSize--;
                tmpBufSize--;
            }
        }
    }
}
