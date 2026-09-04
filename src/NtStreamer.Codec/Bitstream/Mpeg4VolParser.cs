using System;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Разбор Video Object Layer (VOL) header MPEG-4 Part 2 (ISO/IEC 14496-2 §6.2.3 / §6.3.3)
/// для получения ширины и высоты кадра. Размеры лежат в полях
/// video_object_layer_width(13) / video_object_layer_height(13), к которым нужно дойти
/// через ряд условных полей и marker-бит, поэтому читаем битово.
/// </summary>
public static class Mpeg4VolParser
{
    // video_object_layer_start_code: 0x00000120..0x0000012F
    private const byte VolStartCodeMin = 0x20;
    private const byte VolStartCodeMax = 0x2F;

    public static bool TryParseDimensions(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;

        int volAt = FindVolStartCode(data);
        if (volAt < 0)
            return false;

        // Пропускаем 4-байтный start code (00 00 01 2x); дальше идёт тело VOL.
        int bodyStart = volAt + 4;
        if (bodyStart >= data.Length)
            return false;

        var br = new MsbBitReader(data.Slice(bodyStart));

        br.ReadBit();                                    // random_accessible_vol
        int videoObjectTypeIndication = br.Read(8);      // video_object_type_indication
        _ = videoObjectTypeIndication;

        int isObjectLayerIdentifier = br.ReadBit();      // is_object_layer_identifier
        int videoObjectLayerVerId = 1;
        if (isObjectLayerIdentifier != 0)
        {
            videoObjectLayerVerId = br.Read(4);          // video_object_layer_verid
            br.Read(3);                                  // video_object_layer_priority
        }

        int aspectRatioInfo = br.Read(4);                // aspect_ratio_info
        if (aspectRatioInfo == 0x0F)                     // extended_PAR
        {
            br.Read(8);                                  // par_width
            br.Read(8);                                  // par_height
        }

        int volControlParameters = br.ReadBit();         // vol_control_parameters
        if (volControlParameters != 0)
        {
            br.Read(2);                                  // chroma_format
            br.ReadBit();                                // low_delay
            int vbvParameters = br.ReadBit();            // vbv_parameters
            if (vbvParameters != 0)
            {
                br.Read(15); br.ReadBit();               // first_half_bit_rate + marker
                br.Read(15); br.ReadBit();               // latter_half_bit_rate + marker
                br.Read(15); br.ReadBit();               // first_half_vbv_buffer_size + marker
                br.Read(3);                              // latter_half_vbv_buffer_size
                br.Read(11); br.ReadBit();               // first_half_vbv_occupancy + marker
                br.Read(15); br.ReadBit();               // latter_half_vbv_occupancy + marker
            }
        }

        int videoObjectLayerShape = br.Read(2);          // video_object_layer_shape
        if (videoObjectLayerShape == 3 && videoObjectLayerVerId != 1) // "grayscale" + verid != 1
            br.Read(4);                                  // video_object_layer_shape_extension

        br.ReadBit();                                    // marker_bit
        int vopTimeIncrementResolution = br.Read(16);    // vop_time_increment_resolution
        br.ReadBit();                                    // marker_bit

        int fixedVopRate = br.ReadBit();                 // fixed_vop_rate
        if (fixedVopRate != 0)
        {
            // fixed_vop_time_increment: ceil(log2(vop_time_increment_resolution)) бит.
            int bits = CeilLog2(vopTimeIncrementResolution);
            if (bits > 0)
                br.Read(bits);
        }

        // Размеры присутствуют только для прямоугольной формы (shape == 0 = rectangular).
        if (videoObjectLayerShape == 0)
        {
            br.ReadBit();                                // marker_bit
            int w = br.Read(13);                         // video_object_layer_width
            br.ReadBit();                                // marker_bit
            int h = br.Read(13);                         // video_object_layer_height
            br.ReadBit();                                // marker_bit

            if (br.HasError || w <= 0 || h <= 0)
                return false;

            width = w;
            height = h;
            return true;
        }

        return false;
    }

    private static int FindVolStartCode(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i + 4 <= data.Length; i++)
        {
            if (data[i] == 0x00 && data[i + 1] == 0x00 && data[i + 2] == 0x01 &&
                data[i + 3] >= VolStartCodeMin && data[i + 3] <= VolStartCodeMax)
            {
                return i;
            }
        }
        return -1;
    }

    private static int CeilLog2(int value)
    {
        if (value <= 1)
            return value <= 0 ? 0 : 1;
        int bits = 0;
        int v = value - 1;
        while (v > 0)
        {
            v >>= 1;
            bits++;
        }
        return bits;
    }
}
