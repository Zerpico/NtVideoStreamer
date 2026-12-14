using System;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Разбор HEVC (H.265) SPS для получения ширины, высоты, FPS и profile/tier/level.
/// Формат SPS отличается от H.264: 2-байтный NAL header, profile_tier_level(),
/// pic_width/height_in_luma_samples задаются в пикселях (ue(v)), кроп через conformance window.
/// Ссылки: ITU-T H.265 §7.3.2.2 (SPS RBSP), §7.3.3 (profile_tier_level),
/// §7.3.4 (scaling_list_data), §7.3.7 (st_ref_pic_set), §E.2.1 (vui_parameters).
/// </summary>
public static class H265NalParser
{
    /// <summary>
    /// Декодирует HEVC SPS. Возвращает false, если это не SPS или буфер пуст.
    /// width/height валидны при true; fps == 0, если VUI timing отсутствует или разбор
    /// не дошёл до него. Разбор устойчив к выходу за границы (обёрнут в try/catch).
    /// </summary>
    public static bool H265DecodeSps(
        ReadOnlySpan<byte> buffer,
        out int profileSpace, out int tierFlag, out int profileIdc, out int levelIdc,
        out int width, out int height, out double fps, out uint compatibilityFlags,
        out int chromaFormatIdc, out int bitDepthLuma, out int bitDepthChroma)
    {
        profileSpace = 0;
        tierFlag = 0;
        profileIdc = 0;
        levelIdc = 0;
        width = 0;
        height = 0;
        fps = 0;
        compatibilityFlags = 0;
        chromaFormatIdc = 1;
        bitDepthLuma = 8;
        bitDepthChroma = 8;

        if (buffer.Length < 3)
            return false;

        // HEVC NAL header - 2 байта: forbidden_zero_bit(1) nal_unit_type(6) nuh_layer_id(6) nuh_temporal_id_plus1(3)
        int nalType = (buffer[0] >> 1) & 0x3F;
        if (nalType != 33) // 33 = SPS_NUT
            return false;

        Span<byte> buf = new byte[buffer.Length];
        buffer.CopyTo(buf);
        uint bufLen = (uint)buffer.Length;
        NalBitReader.DeEmulationPrevention(ref buf, ref bufLen);

        uint pos = 0;
        uint len = bufLen;

        try
        {
            // Пропускаем 2-байтный NAL header.
            NalBitReader.U(16, buf, len, ref pos);

            NalBitReader.U(4, buf, len, ref pos);                       // sps_video_parameter_set_id u(4)
            uint maxSubLayersMinus1 = NalBitReader.U(3, buf, len, ref pos); // sps_max_sub_layers_minus1 u(3)
            NalBitReader.U(1, buf, len, ref pos);                       // sps_temporal_id_nesting_flag u(1)

            // profile_tier_level(1, sps_max_sub_layers_minus1)
            ParseProfileTierLevel(buf, len, ref pos, maxSubLayersMinus1,
                out profileSpace, out tierFlag, out profileIdc, out levelIdc, out compatibilityFlags);

            NalBitReader.Ue(buf, len, ref pos);                         // sps_seq_parameter_set_id ue(v)

            uint parsedChromaFormatIdc = NalBitReader.Ue(buf, len, ref pos); // chroma_format_idc ue(v)
            chromaFormatIdc = (int)parsedChromaFormatIdc;
            if (parsedChromaFormatIdc == 3)
                NalBitReader.U(1, buf, len, ref pos);                   // separate_colour_plane_flag u(1)

            uint picWidth = NalBitReader.Ue(buf, len, ref pos);         // pic_width_in_luma_samples ue(v)
            uint picHeight = NalBitReader.Ue(buf, len, ref pos);        // pic_height_in_luma_samples ue(v)

            width = (int)picWidth;
            height = (int)picHeight;

            // conformance_window_flag u(1)
            uint conformanceWindowFlag = NalBitReader.U(1, buf, len, ref pos);
            if (conformanceWindowFlag != 0)
            {
                uint confWinLeft = NalBitReader.Ue(buf, len, ref pos);
                uint confWinRight = NalBitReader.Ue(buf, len, ref pos);
                uint confWinTop = NalBitReader.Ue(buf, len, ref pos);
                uint confWinBottom = NalBitReader.Ue(buf, len, ref pos);

                // SubWidthC / SubHeightC согласно chroma_format_idc (Table 6-1).
                // 0=monochrome(1,1), 1=4:2:0(2,2), 2=4:2:2(2,1), 3=4:4:4(1,1 либо separate).
                int subWidthC = (parsedChromaFormatIdc == 1 || parsedChromaFormatIdc == 2) ? 2 : 1;
                int subHeightC = (parsedChromaFormatIdc == 1) ? 2 : 1;

                width -= (int)(confWinLeft + confWinRight) * subWidthC;
                height -= (int)(confWinTop + confWinBottom) * subHeightC;
            }

            // Дальше - только для получения VUI timing (FPS). Если что-то пойдёт не так,
            // width/height уже установлены, а fps останется 0.
            uint bitDepthLumaMinus8 = NalBitReader.Ue(buf, len, ref pos);   // bit_depth_luma_minus8
            uint bitDepthChromaMinus8 = NalBitReader.Ue(buf, len, ref pos); // bit_depth_chroma_minus8
            bitDepthLuma = (int)bitDepthLumaMinus8 + 8;
            bitDepthChroma = (int)bitDepthChromaMinus8 + 8;
            uint log2MaxPocLsbMinus4 = NalBitReader.Ue(buf, len, ref pos);  // log2_max_pic_order_cnt_lsb_minus4
            _log2MaxPocLsb = (int)(log2MaxPocLsbMinus4 + 4);

            uint subLayerOrderingInfoPresent = NalBitReader.U(1, buf, len, ref pos);
            uint startLayer = subLayerOrderingInfoPresent != 0 ? 0 : maxSubLayersMinus1;
            for (uint i = startLayer; i <= maxSubLayersMinus1; i++)
            {
                NalBitReader.Ue(buf, len, ref pos); // sps_max_dec_pic_buffering_minus1[i]
                NalBitReader.Ue(buf, len, ref pos); // sps_max_num_reorder_pics[i]
                NalBitReader.Ue(buf, len, ref pos); // sps_max_latency_increase_plus1[i]
            }

            NalBitReader.Ue(buf, len, ref pos); // log2_min_luma_coding_block_size_minus3
            NalBitReader.Ue(buf, len, ref pos); // log2_diff_max_min_luma_coding_block_size
            NalBitReader.Ue(buf, len, ref pos); // log2_min_luma_transform_block_size_minus2
            NalBitReader.Ue(buf, len, ref pos); // log2_diff_max_min_luma_transform_block_size
            NalBitReader.Ue(buf, len, ref pos); // max_transform_hierarchy_depth_inter
            NalBitReader.Ue(buf, len, ref pos); // max_transform_hierarchy_depth_intra

            uint scalingListEnabled = NalBitReader.U(1, buf, len, ref pos); // scaling_list_enabled_flag
            if (scalingListEnabled != 0)
            {
                uint scalingListDataPresent = NalBitReader.U(1, buf, len, ref pos); // sps_scaling_list_data_present_flag
                if (scalingListDataPresent != 0)
                    SkipScalingListData(buf, len, ref pos);
            }

            NalBitReader.U(1, buf, len, ref pos); // amp_enabled_flag
            NalBitReader.U(1, buf, len, ref pos); // sample_adaptive_offset_enabled_flag

            uint pcmEnabled = NalBitReader.U(1, buf, len, ref pos); // pcm_enabled_flag
            if (pcmEnabled != 0)
            {
                NalBitReader.U(4, buf, len, ref pos); // pcm_sample_bit_depth_luma_minus1
                NalBitReader.U(4, buf, len, ref pos); // pcm_sample_bit_depth_chroma_minus1
                NalBitReader.Ue(buf, len, ref pos);   // log2_min_pcm_luma_coding_block_size_minus3
                NalBitReader.Ue(buf, len, ref pos);   // log2_diff_max_min_pcm_luma_coding_block_size
                NalBitReader.U(1, buf, len, ref pos); // pcm_loop_filter_disabled_flag
            }

            uint numShortTermRps = NalBitReader.Ue(buf, len, ref pos); // num_short_term_ref_pic_sets
            SkipShortTermRefPicSets(buf, len, ref pos, numShortTermRps);

            uint longTermRefPicsPresent = NalBitReader.U(1, buf, len, ref pos); // long_term_ref_pics_present_flag
            if (longTermRefPicsPresent != 0)
            {
                uint numLongTermRefPics = NalBitReader.Ue(buf, len, ref pos); // num_long_term_ref_pics_sps
                // log2_max_pic_order_cnt_lsb_minus4 читался выше; нам нужна его величина для
                // lt_ref_pic_poc_lsb_sps u(v). Пересчитывать поле мы не сохранили -
                // поэтому используем сохранённую величину.
                for (uint i = 0; i < numLongTermRefPics; i++)
                {
                    NalBitReader.U((uint)_log2MaxPocLsb, buf, len, ref pos); // lt_ref_pic_poc_lsb_sps[i]
                    NalBitReader.U(1, buf, len, ref pos);                    // used_by_curr_pic_lt_sps_flag[i]
                }
            }

            NalBitReader.U(1, buf, len, ref pos); // sps_temporal_mvp_enabled_flag
            NalBitReader.U(1, buf, len, ref pos); // strong_intra_smoothing_enabled_flag

            uint vuiParametersPresent = NalBitReader.U(1, buf, len, ref pos); // vui_parameters_present_flag
            if (vuiParametersPresent != 0)
            {
                ParseVuiForFps(buf, len, ref pos, maxSubLayersMinus1, out fps);
            }
        }
        catch
        {
            // Разбор мог выйти за границы на кривом/усечённом SPS.
            // width/height, полученные до сбоя, остаются валидными.
        }

        return true;
    }

    // log2_max_pic_order_cnt_lsb_minus4 нужен позже для lt_ref_pic_poc_lsb_sps.
    // Хранится в ThreadStatic, т.к. парсер статический и потенциально многопоточный.
    [ThreadStatic] private static int _log2MaxPocLsb;

    private static void ParseProfileTierLevel(
        ReadOnlySpan<byte> buf, uint len, ref uint pos, uint maxSubLayersMinus1,
        out int profileSpace, out int tierFlag, out int profileIdc, out int levelIdc,
        out uint compatibilityFlags)
    {
        // general_profile_space u(2), general_tier_flag u(1), general_profile_idc u(5)
        profileSpace = (int)NalBitReader.U(2, buf, len, ref pos);
        tierFlag = (int)NalBitReader.U(1, buf, len, ref pos);
        profileIdc = (int)NalBitReader.U(5, buf, len, ref pos);

        // general_profile_compatibility_flag[32] - 32 бита (нужны для codec-строки RFC 6381).
        compatibilityFlags = NalBitReader.U(32, buf, len, ref pos);

        // general_progressive_source_flag, general_interlaced_source_flag,
        // general_non_packed_constraint_flag, general_frame_only_constraint_flag (4 бита)
        // + 44 бита reserved/constraint = 48 бит суммарно.
        NalBitReader.U(32, buf, len, ref pos);
        NalBitReader.U(16, buf, len, ref pos);

        // general_level_idc u(8)
        levelIdc = (int)NalBitReader.U(8, buf, len, ref pos);

        if (maxSubLayersMinus1 > 8)
            maxSubLayersMinus1 = 8; // защита от кривых данных

        Span<uint> subLayerProfilePresent = stackalloc uint[8];
        Span<uint> subLayerLevelPresent = stackalloc uint[8];
        for (uint i = 0; i < maxSubLayersMinus1; i++)
        {
            subLayerProfilePresent[(int)i] = NalBitReader.U(1, buf, len, ref pos);
            subLayerLevelPresent[(int)i] = NalBitReader.U(1, buf, len, ref pos);
        }

        // reserved_zero_2bits[i] для i от maxSubLayersMinus1 до 7 (выравнивание).
        if (maxSubLayersMinus1 > 0)
        {
            for (uint i = maxSubLayersMinus1; i < 8; i++)
                NalBitReader.U(2, buf, len, ref pos);
        }

        for (uint i = 0; i < maxSubLayersMinus1; i++)
        {
            if (subLayerProfilePresent[(int)i] != 0)
            {
                // sub_layer_profile_space(2)+tier(1)+profile_idc(5)=8, compatibility[32]=32,
                // constraint flags = 48 бит.
                NalBitReader.U(8, buf, len, ref pos);
                NalBitReader.U(32, buf, len, ref pos);
                NalBitReader.U(32, buf, len, ref pos);
                NalBitReader.U(16, buf, len, ref pos);
            }
            if (subLayerLevelPresent[(int)i] != 0)
                NalBitReader.U(8, buf, len, ref pos); // sub_layer_level_idc[i]
        }
    }

    private static void SkipScalingListData(ReadOnlySpan<byte> buf, uint len, ref uint pos)
    {
        for (int sizeId = 0; sizeId < 4; sizeId++)
        {
            int matrixStep = (sizeId == 3) ? 3 : 1;
            for (int matrixId = 0; matrixId < 6; matrixId += matrixStep)
            {
                uint predModeFlag = NalBitReader.U(1, buf, len, ref pos); // scaling_list_pred_mode_flag
                if (predModeFlag == 0)
                {
                    NalBitReader.Ue(buf, len, ref pos); // scaling_list_pred_matrix_id_delta
                }
                else
                {
                    int coefNum = Math.Min(64, 1 << (4 + (sizeId << 1)));
                    if (sizeId > 1)
                        NalBitReader.Se(buf, len, ref pos); // scaling_list_dc_coef_minus8
                    for (int i = 0; i < coefNum; i++)
                        NalBitReader.Se(buf, len, ref pos); // scaling_list_delta_coef
                }
            }
        }
    }

    private static void SkipShortTermRefPicSets(ReadOnlySpan<byte> buf, uint len, ref uint pos, uint numShortTermRps)
    {
        // Полный разбор st_ref_pic_set() требует запоминать NumDeltaPocs предыдущих наборов.
        Span<int> numDeltaPocs = numShortTermRps <= 64
            ? stackalloc int[64]
            : new int[numShortTermRps];

        for (uint stRpsIdx = 0; stRpsIdx < numShortTermRps; stRpsIdx++)
        {
            uint interRpsPredFlag = 0;
            if (stRpsIdx != 0)
                interRpsPredFlag = NalBitReader.U(1, buf, len, ref pos); // inter_ref_pic_set_prediction_flag

            if (interRpsPredFlag != 0)
            {
                // delta_idx_minus1 присутствует только когда stRpsIdx == num_short_term_ref_pic_sets,
                // что внутри SPS не встречается (это для slice header). Здесь всегда 0.
                NalBitReader.U(1, buf, len, ref pos); // delta_rps_sign
                NalBitReader.Ue(buf, len, ref pos);   // abs_delta_rps_minus1

                int refRpsIdx = (int)stRpsIdx - 1;
                int refNumDeltaPocs = numDeltaPocs[refRpsIdx];
                int newNumDeltaPocs = 0;
                for (int j = 0; j <= refNumDeltaPocs; j++)
                {
                    uint usedByCurrPicFlag = NalBitReader.U(1, buf, len, ref pos);
                    uint useDeltaFlag = 0;
                    if (usedByCurrPicFlag == 0)
                        useDeltaFlag = NalBitReader.U(1, buf, len, ref pos);
                    if (usedByCurrPicFlag != 0 || useDeltaFlag != 0)
                        newNumDeltaPocs++;
                }
                numDeltaPocs[(int)stRpsIdx] = newNumDeltaPocs;
            }
            else
            {
                uint numNegativePics = NalBitReader.Ue(buf, len, ref pos);
                uint numPositivePics = NalBitReader.Ue(buf, len, ref pos);
                numDeltaPocs[(int)stRpsIdx] = (int)(numNegativePics + numPositivePics);

                for (uint i = 0; i < numNegativePics; i++)
                {
                    NalBitReader.Ue(buf, len, ref pos); // delta_poc_s0_minus1[i]
                    NalBitReader.U(1, buf, len, ref pos); // used_by_curr_pic_s0_flag[i]
                }
                for (uint i = 0; i < numPositivePics; i++)
                {
                    NalBitReader.Ue(buf, len, ref pos); // delta_poc_s1_minus1[i]
                    NalBitReader.U(1, buf, len, ref pos); // used_by_curr_pic_s1_flag[i]
                }
            }
        }
    }

    private static void ParseVuiForFps(
        ReadOnlySpan<byte> buf, uint len, ref uint pos, uint maxSubLayersMinus1, out double fps)
    {
        fps = 0;

        uint aspectRatioInfoPresent = NalBitReader.U(1, buf, len, ref pos);
        if (aspectRatioInfoPresent != 0)
        {
            uint aspectRatioIdc = NalBitReader.U(8, buf, len, ref pos);
            if (aspectRatioIdc == 255) // EXTENDED_SAR
            {
                NalBitReader.U(16, buf, len, ref pos); // sar_width
                NalBitReader.U(16, buf, len, ref pos); // sar_height
            }
        }

        uint overscanInfoPresent = NalBitReader.U(1, buf, len, ref pos);
        if (overscanInfoPresent != 0)
            NalBitReader.U(1, buf, len, ref pos); // overscan_appropriate_flag

        uint videoSignalTypePresent = NalBitReader.U(1, buf, len, ref pos);
        if (videoSignalTypePresent != 0)
        {
            NalBitReader.U(3, buf, len, ref pos); // video_format
            NalBitReader.U(1, buf, len, ref pos); // video_full_range_flag
            uint colourDescriptionPresent = NalBitReader.U(1, buf, len, ref pos);
            if (colourDescriptionPresent != 0)
            {
                NalBitReader.U(8, buf, len, ref pos); // colour_primaries
                NalBitReader.U(8, buf, len, ref pos); // transfer_characteristics
                NalBitReader.U(8, buf, len, ref pos); // matrix_coeffs
            }
        }

        uint chromaLocInfoPresent = NalBitReader.U(1, buf, len, ref pos);
        if (chromaLocInfoPresent != 0)
        {
            NalBitReader.Ue(buf, len, ref pos); // chroma_sample_loc_type_top_field
            NalBitReader.Ue(buf, len, ref pos); // chroma_sample_loc_type_bottom_field
        }

        NalBitReader.U(1, buf, len, ref pos); // neutral_chroma_indication_flag
        NalBitReader.U(1, buf, len, ref pos); // field_seq_flag
        NalBitReader.U(1, buf, len, ref pos); // frame_field_info_present_flag

        uint defaultDisplayWindowFlag = NalBitReader.U(1, buf, len, ref pos);
        if (defaultDisplayWindowFlag != 0)
        {
            NalBitReader.Ue(buf, len, ref pos); // def_disp_win_left_offset
            NalBitReader.Ue(buf, len, ref pos); // def_disp_win_right_offset
            NalBitReader.Ue(buf, len, ref pos); // def_disp_win_top_offset
            NalBitReader.Ue(buf, len, ref pos); // def_disp_win_bottom_offset
        }

        uint vuiTimingInfoPresent = NalBitReader.U(1, buf, len, ref pos);
        if (vuiTimingInfoPresent != 0)
        {
            uint numUnitsInTick = NalBitReader.U(32, buf, len, ref pos); // vui_num_units_in_tick
            uint timeScale = NalBitReader.U(32, buf, len, ref pos);      // vui_time_scale
            // В HEVC (E.2.1) тик - длительность КАДРА, поэтому делителя 2 (как в H.264) нет.
            if (numUnitsInTick != 0)
                fps = timeScale / (double)numUnitsInTick;
        }
    }
}
