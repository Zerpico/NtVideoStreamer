using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NtStreamer.Common.Codec;

public unsafe static class H264Nal
{
    public static int Ue(byte* pBuff, int nLen, ref int nStartBit)
    {
        if (nStartBit == nLen * 8)
        {
            return 0;
        }
        //Рассчитайте количество 0 битов
        int nZeroNum = 0;
        while (nStartBit < nLen * 8)
        {
            if ((pBuff[nStartBit / 8] & (0x80 >> (nStartBit % 8))) > 0) //&: побитовое И, % остаток
            {
                break;
            }
            nZeroNum++;
            nStartBit++;
        }
        nStartBit++;


        //Результаты расчетов
        int dwRet = 0;
        for (uint i = 0; i < nZeroNum; i++)
        {
            if (nStartBit >= nLen * 8)
            {
                break;
            }
            dwRet <<= 1;
            if ((pBuff[nStartBit / 8] & (0x80 >> (nStartBit % 8))) > 0)
            {
                dwRet += 1;
            }
            nStartBit++;
        }
        return (1 << nZeroNum) - 1 + dwRet;
    }

    public static int Se(byte* pBuff, int nLen, ref int nStartBit)
    {
        int UeVal = Ue(pBuff, nLen, ref nStartBit);
        double k = UeVal;
        //Функция ceil используется для нахождения наименьшего целого числа, не меньшего заданного действительного числа. ceil(2)=ceil(1.2)=cei(1.5)=2.00
        var nValue = Math.Ceiling(k / 2);
        if (UeVal % 2 == 0)
            nValue = -nValue;
        return (int)nValue;
    }

    public static int U(int BitCount, byte* buf, int len, ref int nStartBit)
    {
        var dwRet = 0;
        len *= 8;
        for (var i = 0; i < BitCount; i++)
        {
            if (nStartBit > len)
            {
                break;
            }
            dwRet <<= 1;
            if ((buf[nStartBit / 8] & (0x80 >> (nStartBit % 8))) > 0)
            {
                dwRet += 1;
            }
            nStartBit++;
        }
        return dwRet;
    }

    public static void DeEmulationPrevention(byte* buf, int* buf_size)
    {
        int i = 0, j = 0;
        byte* tmp_ptr = null;
        int tmp_buf_size = 0;
        int val = 0;

        tmp_ptr = buf;
        tmp_buf_size = *buf_size;
        for (i = 0; i < (tmp_buf_size - 2); i++)
        {
            //check for 0x000003  
            val = (tmp_ptr[i] ^ 0x00) + (tmp_ptr[i + 1] ^ 0x00) + (tmp_ptr[i + 2] ^ 0x03);
            if (val == 0)
            {
                //kick out 0x03  
                for (j = i + 2; j < tmp_buf_size - 1; j++)
                    tmp_ptr[j] = tmp_ptr[j + 1];

                //and so we should devrease bufsize  
                (*buf_size)--;
            }
        }
    }

    public static bool h264_decode_sps(byte* buf, int nLen, out int width, out int height, out int fps)
    {
        if (buf == null || nLen == 0)
        {
            width = height = fps = 0;
            return false;
        }

        var StartBit = 0;
        // fps=0;  
        DeEmulationPrevention(buf, &nLen);

        var forbidden_zero_bit = U(1, buf, nLen, ref StartBit);
        var nal_ref_idc = U(2, buf, nLen, ref StartBit);
        var nal_unit_type = U(5, buf, nLen, ref StartBit);
        if (nal_unit_type == 7)
        {
            var profile_idc = U(8, buf, nLen, ref StartBit);
            var constraint_set0_flag = U(1, buf, nLen, ref StartBit);//(buf[1] & 0x80)>>7;  
            var constraint_set1_flag = U(1, buf, nLen, ref StartBit);//(buf[1] & 0x40)>>6;  
            var constraint_set2_flag = U(1, buf, nLen, ref StartBit);//(buf[1] & 0x20)>>5;  
            var constraint_set3_flag = U(1, buf, nLen, ref StartBit);//(buf[1] & 0x10)>>4;  
            var reserved_zero_4bits = U(4, buf, nLen, ref StartBit);
            var level_idc = U(8, buf, nLen, ref StartBit);

            var seq_parameter_set_id = Ue(buf, nLen, ref StartBit);

            if (profile_idc == 100 || profile_idc == 110 ||
                profile_idc == 122 || profile_idc == 144)
            {
                int chroma_format_idc = Ue(buf, nLen, ref StartBit);
                if (chroma_format_idc == 3)
                    U(1, buf, nLen, ref StartBit);
                var bit_depth_luma_minus8 = Ue(buf, nLen, ref StartBit);
                var bit_depth_chroma_minus8 = Ue(buf, nLen, ref StartBit);
                var qpprime_y_zero_transform_bypass_flag = U(1, buf, nLen, ref StartBit);
                var seq_scaling_matrix_present_flag = U(1, buf, nLen, ref StartBit);

                int[] seq_scaling_list_present_flag = new int[8];
                if (seq_scaling_matrix_present_flag > 0)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        seq_scaling_list_present_flag[i] = U(1, buf, nLen, ref StartBit);
                    }
                }
            }
            int log2_max_frame_num_minus4 = Ue(buf, nLen, ref StartBit);
            int pic_order_cnt_type = Ue(buf, nLen, ref StartBit);
            if (pic_order_cnt_type == 0)
                Ue(buf, nLen, ref StartBit);
            else if (pic_order_cnt_type == 1)
            {
                var delta_pic_order_always_zero_flag = U(1, buf, nLen, ref StartBit);
                var offset_for_non_ref_pic = Se(buf, nLen, ref StartBit);
                var offset_for_top_to_bottom_field = Se(buf, nLen, ref StartBit);
                var num_ref_frames_in_pic_order_cnt_cycle = Ue(buf, nLen, ref StartBit);

                int* offset_for_ref_frame = stackalloc int[num_ref_frames_in_pic_order_cnt_cycle];
                for (int i = 0; i < num_ref_frames_in_pic_order_cnt_cycle; i++)
                    offset_for_ref_frame[i] = Se(buf, nLen, ref StartBit);
            }
            int num_ref_frames = Ue(buf, nLen, ref StartBit);
            int gaps_in_frame_num_value_allowed_flag = U(1, buf, nLen, ref StartBit);
            int pic_width_in_mbs_minus1 = Ue(buf, nLen, ref StartBit);
            int pic_height_in_map_units_minus1 = Ue(buf, nLen, ref StartBit);

            Console.WriteLine("num_ref_frames:{0}", num_ref_frames);
            width = (pic_width_in_mbs_minus1 + 1) * 16;
            height = (pic_height_in_map_units_minus1 + 1) * 16;

            int frame_mbs_only_flag = U(1, buf, nLen, ref StartBit);
            if (!(frame_mbs_only_flag > 0))
                U(1, buf, nLen, ref StartBit);

            int direct_8x8_inference_flag = U(1, buf, nLen, ref StartBit);
            int frame_cropping_flag = U(1, buf, nLen, ref StartBit);
            if (frame_cropping_flag > 0)
            {
                int frame_crop_left_offset = Ue(buf, nLen, ref StartBit);
                int frame_crop_right_offset = Ue(buf, nLen, ref StartBit);
                int frame_crop_top_offset = Ue(buf, nLen, ref StartBit);
                int frame_crop_bottom_offset = Ue(buf, nLen, ref StartBit);
            }
            int vui_parameter_present_flag = U(1, buf, nLen, ref StartBit);
            Console.WriteLine("vui_parameter_present_flag:{0}", vui_parameter_present_flag);
            fps = 0;
            if (vui_parameter_present_flag > 0)
            {
                int aspect_ratio_info_present_flag = U(1, buf, nLen, ref StartBit);
                if (aspect_ratio_info_present_flag > 0)
                {
                    int aspect_ratio_idc = U(8, buf, nLen, ref StartBit);
                    if (aspect_ratio_idc == 255)
                    {
                        int sar_width = U(16, buf, nLen, ref StartBit);
                        int sar_height = U(16, buf, nLen, ref StartBit);
                    }
                }
                int overscan_info_present_flag = U(1, buf, nLen, ref StartBit);
                if (overscan_info_present_flag > 0)
                    U(1, buf, nLen, ref StartBit);
                int video_signal_type_present_flag = U(1, buf, nLen, ref StartBit);
                if (video_signal_type_present_flag > 0)
                {
                    int video_format = U(3, buf, nLen, ref StartBit);
                    int video_full_range_flag = U(1, buf, nLen, ref StartBit);
                    int colour_description_present_flag = U(1, buf, nLen, ref StartBit);
                    if (colour_description_present_flag > 0)
                    {
                        int colour_primaries = U(8, buf, nLen, ref StartBit);
                        int transfer_characteristics = U(8, buf, nLen, ref StartBit);
                        int matrix_coefficients = U(8, buf, nLen, ref StartBit);
                    }
                }
                int chroma_loc_info_present_flag = U(1, buf, nLen, ref StartBit);
                if (chroma_loc_info_present_flag > 0)
                {
                    int chroma_sample_loc_type_top_field = Ue(buf, nLen, ref StartBit);
                    int chroma_sample_loc_type_bottom_field = Ue(buf, nLen, ref StartBit);
                }
                int timing_info_present_flag = U(1, buf, nLen, ref StartBit);

                if (timing_info_present_flag > 0)
                {
                    int num_units_in_tick = U(32, buf, nLen, ref StartBit);
                    int time_scale = U(32, buf, nLen, ref StartBit);
                    fps = time_scale / num_units_in_tick;
                    int fixed_frame_rate_flag = U(1, buf, nLen, ref StartBit);
                    if (fixed_frame_rate_flag > 0)
                    {
                        fps /= 2;
                    }
                }
            }
            return true;
        }
        width = height = fps = 0;
        return false;
    }
}
