using System;

namespace NtStreamer.Codec.Bitstream;

public static class H264NalParser
{
    // Профили, для которых в SPS присутствуют chroma_format_idc и scaling-матрицы
    // (H.264 §7.3.2.1.1 включая High 4:4:4 Predictive 244 и constraint-профили 2016/2019).
    private static readonly HashSet<int> ChromaProfiles = new()
    {
        100, 110, 122, 244, 44, 83, 86, 118, 128, 138, 139, 134, 135,
    };

    /// <summary>
    /// Декодирование SPS для получения ширины, высоты и FPS. <paramref name="fps"/> = 0, если
    /// в SPS нет VUI timing info (тогда fps берётся из контейнера).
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
        uint nLen = bufLen;

        uint forbiddenZeroBit = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint nalRefIdc = NalBitReader.U(2, mutableBuffer, nLen, ref startBit);
        uint nalUnitType = NalBitReader.U(5, mutableBuffer, nLen, ref startBit);

        if (nalUnitType != 7) // не SPS
            return false;

        profileIdc = (int)NalBitReader.U(8, mutableBuffer, nLen, ref startBit);
        uint constraintSet0Flag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint constraintSet1Flag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint constraintSet2Flag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint constraintSet3Flag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint reservedZero4Bits = NalBitReader.U(4, mutableBuffer, nLen, ref startBit);
        uint levelIdc = NalBitReader.U(8, mutableBuffer, nLen, ref startBit);

        uint seqParameterSetId = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);

        // По умолчанию 4:2:0 (для профилей без явного chroma_format_idc).
        uint chromaFormatIdc = 1;
        uint separateColourPlaneFlag = 0;

        if (ChromaProfiles.Contains(profileIdc))
        {
            chromaFormatIdc = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            if (chromaFormatIdc == 3)
                separateColourPlaneFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);

            uint bitDepthLumaMinus8 = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            uint bitDepthChromaMinus8 = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            uint qpprimeYZeroTransformBypassFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            uint seqScalingMatrixPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);

            if (seqScalingMatrixPresentFlag != 0)
            {
                // scaling-списков 8 или 12 (при chroma 4:4:4); при наличии флага нужно
                // пропустить сами данные scaling_list, иначе сместятся все последующие поля
                // (в т.ч. VUI timing → fps).
                var listCount = chromaFormatIdc == 3 ? 12 : 8;
                for (var i = 0; i < listCount; i++)
                {
                    uint seqScalingListPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
                    if (seqScalingListPresentFlag != 0)
                        SkipScalingList(mutableBuffer, nLen, ref startBit, i < 6 ? 16 : 64);
                }
            }
        }

        uint log2MaxFrameNumMinus4 = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
        uint picOrderCntType = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);

        if (picOrderCntType == 0)
        {
            uint log2MaxPicOrderCntLsbMinus4 = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
        }
        else if (picOrderCntType == 1)
        {
            uint deltaPicOrderAlwaysZeroFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            int offsetForNonRefPic = NalBitReader.Se(mutableBuffer, nLen, ref startBit);
            int offsetForTopToBottomField = NalBitReader.Se(mutableBuffer, nLen, ref startBit);
            uint numRefFramesInPicOrderCntCycle = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);

            for (int i = 0; i < numRefFramesInPicOrderCntCycle; i++)
            {
                int offsetForRefFrame = NalBitReader.Se(mutableBuffer, nLen, ref startBit);
            }
        }

        uint numRefFrames = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
        uint gapsInFrameNumValueAllowedFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint picWidthInMbsMinus1 = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
        uint picHeightInMapUnitsMinus1 = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);

        uint frameMbsOnlyFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        if (frameMbsOnlyFlag == 0)
        {
            uint mbAdaptiveFrameFieldFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        }

        uint direct8x8InferenceFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
        uint frameCroppingFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);

        uint frameCropLeftOffset = 0, frameCropRightOffset = 0, frameCropTopOffset = 0, frameCropBottomOffset = 0;
        if (frameCroppingFlag != 0)
        {
            frameCropLeftOffset = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            frameCropRightOffset = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            frameCropTopOffset = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            frameCropBottomOffset = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
        }

        // Кадровые размеры с учётом interlace и кроппинга (H.264 §7.4.2.1.1).
        var frameHeightInMbs = (2 - (int)frameMbsOnlyFlag) * ((int)picHeightInMapUnitsMinus1 + 1);
        var cropUnitX = 1;
        var cropUnitY = 2 - (int)frameMbsOnlyFlag;
        if (chromaFormatIdc != 0 && separateColourPlaneFlag == 0)
        {
            // 4:2:0 → SubWidthC=2, SubHeightC=2; 4:2:2 → 2/1; 4:4:4 → 1/1.
            cropUnitX = chromaFormatIdc == 3 ? 1 : 2;
            cropUnitY *= chromaFormatIdc == 1 ? 2 : 1;
        }

        width = ((int)picWidthInMbsMinus1 + 1) * 16
                - ((int)frameCropLeftOffset + (int)frameCropRightOffset) * cropUnitX;
        height = frameHeightInMbs * 16
                 - ((int)frameCropTopOffset + (int)frameCropBottomOffset) * cropUnitY;

        uint vuiParameterPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);

        if (vuiParameterPresentFlag != 0)
        {
            uint aspectRatioInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            if (aspectRatioInfoPresentFlag != 0)
            {
                uint aspectRatioIdc = NalBitReader.U(8, mutableBuffer, nLen, ref startBit);
                if (aspectRatioIdc == 255)
                {
                    uint sarWidth = NalBitReader.U(16, mutableBuffer, nLen, ref startBit);
                    uint sarHeight = NalBitReader.U(16, mutableBuffer, nLen, ref startBit);
                }
            }

            uint overscanInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            if (overscanInfoPresentFlag != 0)
            {
                uint overscanAppropriateFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            }

            uint videoSignalTypePresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            if (videoSignalTypePresentFlag != 0)
            {
                uint videoFormat = NalBitReader.U(3, mutableBuffer, nLen, ref startBit);
                uint videoFullRangeFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
                uint colourDescriptionPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
                if (colourDescriptionPresentFlag != 0)
                {
                    uint colourPrimaries = NalBitReader.U(8, mutableBuffer, nLen, ref startBit);
                    uint transferCharacteristics = NalBitReader.U(8, mutableBuffer, nLen, ref startBit);
                    uint matrixCoefficients = NalBitReader.U(8, mutableBuffer, nLen, ref startBit);
                }
            }

            uint chromaLocInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            if (chromaLocInfoPresentFlag != 0)
            {
                uint chromaSampleLocTypeTopField = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
                uint chromaSampleLocTypeBottomField = NalBitReader.Ue(mutableBuffer, nLen, ref startBit);
            }

            uint timingInfoPresentFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            if (timingInfoPresentFlag != 0)
            {
                uint numUnitsInTick = NalBitReader.U(32, mutableBuffer, nLen, ref startBit);
                uint timeScale = NalBitReader.U(32, mutableBuffer, nLen, ref startBit);
                // H.264 E.2.1: тик — это длительность ПОЛЯ, поэтому делитель 2 безусловный,
                // а не зависит от fixed_frame_rate_flag (так же считает и FFmpeg).
                // Считаем в double: 59.94 fps кодируется как 120000/1001, и целочисленное
                // деление давало бы 59 вместо 119.88.
                if (numUnitsInTick != 0)
                    fps = timeScale / (2.0 * numUnitsInTick);
                uint fixedFrameRateFlag = NalBitReader.U(1, mutableBuffer, nLen, ref startBit);
            }
        }

        return true;
    }

    /// <summary>Пропустить scaling_list (H.264 §7.3.2.1.1.1): только se(v)-delta, без сохранения.</summary>
    private static void SkipScalingList(ReadOnlySpan<byte> buffer, uint nLen, ref uint startBit, int sizeOfScalingList)
    {
        int lastScale = 8;
        int nextScale = 8;
        for (var j = 0; j < sizeOfScalingList; j++)
        {
            if (nextScale != 0)
            {
                var deltaScale = NalBitReader.Se(buffer, nLen, ref startBit);
                nextScale = (lastScale + deltaScale + 256) % 256;
            }

            lastScale = nextScale == 0 ? lastScale : nextScale;
        }
    }
}
