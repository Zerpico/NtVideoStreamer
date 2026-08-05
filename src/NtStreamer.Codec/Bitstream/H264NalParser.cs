using System;

namespace NtStreamer.Codec.Bitstream;

public static class H264NalParser
{
    /// <summary>
    /// Декодирование Exponential Golomb (Ue)
    /// </summary>
    private static uint Ue(ReadOnlySpan<byte> buffer, uint nLen, ref uint nStartBit)
    {
        if (nStartBit == nLen * 8)
            return 0;

        uint nZeroNum = 0;
        while (nStartBit < nLen * 8)
        {
            if ((buffer[(int)(nStartBit / 8)] & (0x80 >> (int)(nStartBit % 8))) != 0)
                break;
            nZeroNum++;
            nStartBit++;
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

    /// <summary>
    /// Декодирование Exponential Golomb со знаком (Se)
    /// </summary>
    private static int Se(ReadOnlySpan<byte> buffer, uint nLen, ref uint nStartBit)
    {
        uint ueVal = Ue(buffer, nLen, ref nStartBit);
        int nValue = (int)Math.Ceiling(ueVal / 2.0);
        if (ueVal % 2 == 0)
            nValue = -nValue;
        return nValue;
    }

    /// <summary>
    /// Чтение фиксированного количества бит
    /// </summary>
    private static uint U(uint bitCount, ReadOnlySpan<byte> buffer, uint nLen, ref uint nStartBit)
    {
        uint dwRet = 0;
        uint lenInBits = nLen * 8;
        for (uint i = 0; i < bitCount; i++)
        {
            if (nStartBit > lenInBits)
                break;
            dwRet <<= 1;
            if ((buffer[(int)(nStartBit / 8)] & (0x80 >> (int)(nStartBit % 8))) != 0)
                dwRet += 1;
            nStartBit++;
        }
        return dwRet;
    }

    /// <summary>
    /// Удаление эмуляционных превентивных байтов (0x03) из H264 NAL
    /// </summary>
    private static void DeEmulationPrevention(ref Span<byte> buffer, ref uint bufferSize)
    {
        int i = 0;
        int j = 0;
        uint tmpBufSize = bufferSize;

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

    /// <summary>
    /// Декодирование SPS для получения ширины, высоты и FPS
    /// </summary>
    public static bool H264DecodeSps(ReadOnlySpan<byte> buffer, out int profileIdc, out int width, out int height, out double fps)
    {
        width = 0;
        height = 0;
        fps = 0;
        profileIdc = 0;

        if (buffer.Length <= 0)
            return false;


        // Копируем данные для модификации (для удаления эмуляционных байтов)
        Span<byte> mutableBuffer = new byte[buffer.Length];
        buffer.CopyTo(mutableBuffer);
        uint bufLen = (uint)buffer.Length;

        DeEmulationPrevention(ref mutableBuffer, ref bufLen);

        uint startBit = 0;
        uint nLenBits = bufLen;

        uint forbiddenZeroBit = U(1, mutableBuffer, nLenBits, ref startBit);
        uint nalRefIdc = U(2, mutableBuffer, nLenBits, ref startBit);
        uint nalUnitType = U(5, mutableBuffer, nLenBits, ref startBit);

        if (nalUnitType == 7) // SPS
        {
            profileIdc = (int)U(8, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet0Flag = U(1, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet1Flag = U(1, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet2Flag = U(1, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet3Flag = U(1, mutableBuffer, nLenBits, ref startBit);
            uint reservedZero4Bits = U(4, mutableBuffer, nLenBits, ref startBit);
            uint levelIdc = U(8, mutableBuffer, nLenBits, ref startBit);

            uint seqParameterSetId = Ue(mutableBuffer, nLenBits, ref startBit);

            if (profileIdc == 100 || profileIdc == 110 || profileIdc == 122 || profileIdc == 144)
            {
                uint chromaFormatIdc = Ue(mutableBuffer, nLenBits, ref startBit);
                if (chromaFormatIdc == 3)
                {
                    uint residualColourTransformFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                }

                uint bitDepthLumaMinus8 = Ue(mutableBuffer, nLenBits, ref startBit);
                uint bitDepthChromaMinus8 = Ue(mutableBuffer, nLenBits, ref startBit);
                uint qpprimeYZeroTransformBypassFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                uint seqScalingMatrixPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);

                if (seqScalingMatrixPresentFlag != 0)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        uint seqScalingListPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                    }
                }
            }

            uint log2MaxFrameNumMinus4 = Ue(mutableBuffer, nLenBits, ref startBit);
            uint picOrderCntType = Ue(mutableBuffer, nLenBits, ref startBit);

            if (picOrderCntType == 0)
            {
                uint log2MaxPicOrderCntLsbMinus4 = Ue(mutableBuffer, nLenBits, ref startBit);
            }
            else if (picOrderCntType == 1)
            {
                uint deltaPicOrderAlwaysZeroFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                int offsetForNonRefPic = Se(mutableBuffer, nLenBits, ref startBit);
                int offsetForTopToBottomField = Se(mutableBuffer, nLenBits, ref startBit);
                uint numRefFramesInPicOrderCntCycle = Ue(mutableBuffer, nLenBits, ref startBit);

                for (int i = 0; i < numRefFramesInPicOrderCntCycle; i++)
                {
                    int offsetForRefFrame = Se(mutableBuffer, nLenBits, ref startBit);
                }
            }

            uint numRefFrames = Ue(mutableBuffer, nLenBits, ref startBit);
            uint gapsInFrameNumValueAllowedFlag = U(1, mutableBuffer, nLenBits, ref startBit);
            uint picWidthInMbsMinus1 = Ue(mutableBuffer, nLenBits, ref startBit);
            uint picHeightInMapUnitsMinus1 = Ue(mutableBuffer, nLenBits, ref startBit);

            width = (int)(picWidthInMbsMinus1 + 1) * 16;
            height = (int)(picHeightInMapUnitsMinus1 + 1) * 16;

            uint frameMbsOnlyFlag = U(1, mutableBuffer, nLenBits, ref startBit);
            if (frameMbsOnlyFlag == 0)
            {
                uint mbAdaptiveFrameFieldFlag = U(1, mutableBuffer, nLenBits, ref startBit);
            }

            uint direct8x8InferenceFlag = U(1, mutableBuffer, nLenBits, ref startBit);
            uint frameCroppingFlag = U(1, mutableBuffer, nLenBits, ref startBit);

            if (frameCroppingFlag != 0)
            {
                uint frameCropLeftOffset = Ue(mutableBuffer, nLenBits, ref startBit);
                uint frameCropRightOffset = Ue(mutableBuffer, nLenBits, ref startBit);
                uint frameCropTopOffset = Ue(mutableBuffer, nLenBits, ref startBit);
                uint frameCropBottomOffset = Ue(mutableBuffer, nLenBits, ref startBit);
            }

            uint vuiParameterPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);

            if (vuiParameterPresentFlag != 0)
            {
                uint aspectRatioInfoPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                if (aspectRatioInfoPresentFlag != 0)
                {
                    uint aspectRatioIdc = U(8, mutableBuffer, nLenBits, ref startBit);
                    if (aspectRatioIdc == 255)
                    {
                        uint sarWidth = U(16, mutableBuffer, nLenBits, ref startBit);
                        uint sarHeight = U(16, mutableBuffer, nLenBits, ref startBit);
                    }
                }

                uint overscanInfoPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                if (overscanInfoPresentFlag != 0)
                {
                    uint overscanAppropriateFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                }

                uint videoSignalTypePresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                if (videoSignalTypePresentFlag != 0)
                {
                    uint videoFormat = U(3, mutableBuffer, nLenBits, ref startBit);
                    uint videoFullRangeFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                    uint colourDescriptionPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                    if (colourDescriptionPresentFlag != 0)
                    {
                        uint colourPrimaries = U(8, mutableBuffer, nLenBits, ref startBit);
                        uint transferCharacteristics = U(8, mutableBuffer, nLenBits, ref startBit);
                        uint matrixCoefficients = U(8, mutableBuffer, nLenBits, ref startBit);
                    }
                }

                uint chromaLocInfoPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                if (chromaLocInfoPresentFlag != 0)
                {
                    uint chromaSampleLocTypeTopField = Ue(mutableBuffer, nLenBits, ref startBit);
                    uint chromaSampleLocTypeBottomField = Ue(mutableBuffer, nLenBits, ref startBit);
                }

                uint timingInfoPresentFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                if (timingInfoPresentFlag != 0)
                {
                    uint numUnitsInTick = U(32, mutableBuffer, nLenBits, ref startBit);
                    uint timeScale = U(32, mutableBuffer, nLenBits, ref startBit);
                    // H.264 E.2.1: тик — это длительность ПОЛЯ, поэтому делитель 2 безусловный,
                    // а не зависит от fixed_frame_rate_flag (так же считает и FFmpeg).
                    // Считаем в double: 59.94 fps кодируется как 120000/1001, и целочисленное
                    // деление давало бы 59 вместо 119.88.
                    if (numUnitsInTick != 0)
                        fps = timeScale / (2.0 * numUnitsInTick);
                    uint fixedFrameRateFlag = U(1, mutableBuffer, nLenBits, ref startBit);
                }
            }
            return true;
        }
        return false;
    }
}
