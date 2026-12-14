using System;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Разбор uncompressed header ключевого кадра VP9 для получения ширины/высоты и профиля.
/// Порт логики webm_vpx_codec_configuration_record_from_vp9() из ZLMediaKit libflv
/// (VP9 bitstream spec v0.6 §6.2, uncompressed_header). Смещения полей размера НЕ фиксированы -
/// зависят от profile и color_space, поэтому нужен именно битовый разбор, а не чтение по offset.
/// </summary>
public static class Vp9FrameParser
{
    /// <summary>
    /// Ключевой кадр VP9 содержит 24-битный frame_sync_code (0x49 0x83 0x42) сразу после
    /// frame_marker(2)/profile/show-existing/frame_type/reserved. На практике он приходится
    /// на байты 1..3 сэмпла.
    /// </summary>
    public static bool IsKeyFrame(ReadOnlySpan<byte> frame)
    {
        return frame.Length >= 4 &&
               frame[1] == 0x49 && frame[2] == 0x83 && frame[3] == 0x42;
    }

    /// <summary>
    /// Разбирает размеры и параметры сжатия из uncompressed header ключевого кадра VP9.
    /// false, если это не ключевой кадр либо разбор вышел за границы.
    /// </summary>
    public static bool TryParseKeyFrame(
        ReadOnlySpan<byte> frame, out int width, out int height, out int profile,
        out int bitDepth, out int chromaSubsampling, out bool fullRange)
    {
        width = 0;
        height = 0;
        profile = 0;
        bitDepth = 8;
        chromaSubsampling = 0;
        fullRange = false;

        if (!IsKeyFrame(frame))
            return false;

        var br = new MsbBitReader(frame);

        br.Read(2);                                   // frame_marker
        profile = br.ReadBit() | (br.ReadBit() << 1); // profile_low_bit | profile_high_bit<<1
        br.Read(4 + 24);                              // (show_existing/frame_type/show_frame/error_resilient) + frame_sync_code

        bitDepth = profile >= 2
            ? (br.ReadBit() == 1 ? 12 : 10)           // ten_or_twelve_bit
            : 8;

        int colorSpace = br.Read(3);
        if (colorSpace != 7)                          // CS_RGB
        {
            fullRange = br.ReadBit() == 1;            // color_range
            if (profile == 1 || profile == 3)         // profile-dependent chroma subsampling
            {
                int subsamplingX = br.ReadBit();
                int subsamplingY = br.ReadBit();
                br.ReadBit();                         // reserved_zero
                chromaSubsampling = (subsamplingX, subsamplingY) switch
                {
                    (1, 1) => 0, // 4:2:0
                    (1, 0) => 2, // 4:2:2
                    (0, 0) => 3, // 4:4:4
                    _ => 4       // 4:4:0
                };
            }
        }
        else if (profile == 1 || profile == 3)
        {
            br.ReadBit();                             // reserved_zero
        }

        int w = br.Read(16) + 1;                      // frame_width_minus_1
        int h = br.Read(16) + 1;                      // frame_height_minus_1

        if (br.HasError || w <= 0 || w > ushort.MaxValue || h <= 0 || h > ushort.MaxValue)
            return false;

        width = w;
        height = h;
        return true;
    }
}
