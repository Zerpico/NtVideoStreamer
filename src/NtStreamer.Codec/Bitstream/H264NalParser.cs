using System;

namespace NtStreamer.Codec.Bitstream;

public static class H264NalParser
{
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

        NalBitReader.DeEmulationPrevention(ref mutableBuffer, ref bufLen);

        uint startBit = 0;
        uint nLenBits = bufLen;

        uint forbiddenZeroBit = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
        uint nalRefIdc = NalBitReader.U(2, mutableBuffer, nLenBits, ref startBit);
        uint nalUnitType = NalBitReader.U(5, mutableBuffer, nLenBits, ref startBit);

        if (nalUnitType == 7) // SPS
        {
            profileIdc = (int)NalBitReader.U(8, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet0Flag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet1Flag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet2Flag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            uint constraintSet3Flag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            uint reservedZero4Bits = NalBitReader.U(4, mutableBuffer, nLenBits, ref startBit);
            uint levelIdc = NalBitReader.U(8, mutableBuffer, nLenBits, ref startBit);

            uint seqParameterSetId = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);

            if (profileIdc == 100 || profileIdc == 110 || profileIdc == 122 || profileIdc == 144)
            {
                uint chromaFormatIdc = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                if (chromaFormatIdc == 3)
                {
                    uint residualColourTransformFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                }

                uint bitDepthLumaMinus8 = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                uint bitDepthChromaMinus8 = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                uint qpprimeYZeroTransformBypassFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                uint seqScalingMatrixPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);

                if (seqScalingMatrixPresentFlag != 0)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        uint seqScalingListPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                    }
                }
            }

            uint log2MaxFrameNumMinus4 = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
            uint picOrderCntType = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);

            if (picOrderCntType == 0)
            {
                uint log2MaxPicOrderCntLsbMinus4 = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
            }
            else if (picOrderCntType == 1)
            {
                uint deltaPicOrderAlwaysZeroFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                int offsetForNonRefPic = NalBitReader.Se(mutableBuffer, nLenBits, ref startBit);
                int offsetForTopToBottomField = NalBitReader.Se(mutableBuffer, nLenBits, ref startBit);
                uint numRefFramesInPicOrderCntCycle = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);

                for (int i = 0; i < numRefFramesInPicOrderCntCycle; i++)
                {
                    int offsetForRefFrame = NalBitReader.Se(mutableBuffer, nLenBits, ref startBit);
                }
            }

            uint numRefFrames = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
            uint gapsInFrameNumValueAllowedFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            uint picWidthInMbsMinus1 = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
            uint picHeightInMapUnitsMinus1 = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);

            width = (int)(picWidthInMbsMinus1 + 1) * 16;
            height = (int)(picHeightInMapUnitsMinus1 + 1) * 16;

            uint frameMbsOnlyFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            if (frameMbsOnlyFlag == 0)
            {
                uint mbAdaptiveFrameFieldFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            }

            uint direct8x8InferenceFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
            uint frameCroppingFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);

            if (frameCroppingFlag != 0)
            {
                uint frameCropLeftOffset = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                uint frameCropRightOffset = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                uint frameCropTopOffset = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                uint frameCropBottomOffset = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
            }

            uint vuiParameterPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);

            if (vuiParameterPresentFlag != 0)
            {
                uint aspectRatioInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                if (aspectRatioInfoPresentFlag != 0)
                {
                    uint aspectRatioIdc = NalBitReader.U(8, mutableBuffer, nLenBits, ref startBit);
                    if (aspectRatioIdc == 255)
                    {
                        uint sarWidth = NalBitReader.U(16, mutableBuffer, nLenBits, ref startBit);
                        uint sarHeight = NalBitReader.U(16, mutableBuffer, nLenBits, ref startBit);
                    }
                }

                uint overscanInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                if (overscanInfoPresentFlag != 0)
                {
                    uint overscanAppropriateFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                }

                uint videoSignalTypePresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                if (videoSignalTypePresentFlag != 0)
                {
                    uint videoFormat = NalBitReader.U(3, mutableBuffer, nLenBits, ref startBit);
                    uint videoFullRangeFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                    uint colourDescriptionPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                    if (colourDescriptionPresentFlag != 0)
                    {
                        uint colourPrimaries = NalBitReader.U(8, mutableBuffer, nLenBits, ref startBit);
                        uint transferCharacteristics = NalBitReader.U(8, mutableBuffer, nLenBits, ref startBit);
                        uint matrixCoefficients = NalBitReader.U(8, mutableBuffer, nLenBits, ref startBit);
                    }
                }

                uint chromaLocInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                if (chromaLocInfoPresentFlag != 0)
                {
                    uint chromaSampleLocTypeTopField = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                    uint chromaSampleLocTypeBottomField = NalBitReader.Ue(mutableBuffer, nLenBits, ref startBit);
                }

                uint timingInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                if (timingInfoPresentFlag != 0)
                {
                    uint numUnitsInTick = NalBitReader.U(32, mutableBuffer, nLenBits, ref startBit);
                    uint timeScale = NalBitReader.U(32, mutableBuffer, nLenBits, ref startBit);
                    // H.264 E.2.1: тик — это длительность ПОЛЯ, поэтому делитель 2 безусловный,
                    // а не зависит от fixed_frame_rate_flag (так же считает и FFmpeg).
                    // Считаем в double: 59.94 fps кодируется как 120000/1001, и целочисленное
                    // деление давало бы 59 вместо 119.88.
                    if (numUnitsInTick != 0)
                        fps = timeScale / (2.0 * numUnitsInTick);
                    uint fixedFrameRateFlag = NalBitReader.U(1, mutableBuffer, nLenBits, ref startBit);
                }
            }
            return true;
        }
        return false;
    }
}
