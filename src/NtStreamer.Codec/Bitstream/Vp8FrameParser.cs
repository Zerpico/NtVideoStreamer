using System;

namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Разбор uncompressed data chunk кадра VP8 (RFC 6386 §9.1) для определения keyframe
/// и размеров. Формат начала кадра:
///   3 байта tag: бит 0 первого байта — key_frame (0 = keyframe);
///   для keyframe далее 3-байтный start code 0x9D 0x01 0x2A и 14-битные width/height.
/// </summary>
public static class Vp8FrameParser
{
    /// <summary>
    /// true, если это ключевой кадр VP8: бит key_frame = 0 И присутствует start code 9D 01 2A.
    /// </summary>
    public static bool IsKeyFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 10)
            return false;
        // key_frame — бит 0 первого байта tag'а: 0 = keyframe.
        if ((frame[0] & 0x01) != 0)
            return false;
        // start code keyframe.
        return frame[3] == 0x9D && frame[4] == 0x01 && frame[5] == 0x2A;
    }

    /// <summary>
    /// Извлекает размеры из keyframe VP8 (little-endian, старшие 2 бита — scale, отбрасываются).
    /// Возвращает false, если это не keyframe или данных недостаточно.
    /// </summary>
    public static bool TryParseKeyFrameDimensions(ReadOnlySpan<byte> frame, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (!IsKeyFrame(frame))
            return false;

        width = ((frame[7] << 8) | frame[6]) & 0x3FFF;
        height = ((frame[9] << 8) | frame[8]) & 0x3FFF;
        return width > 0 && height > 0;
    }
}
