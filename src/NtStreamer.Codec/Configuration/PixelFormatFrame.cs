namespace NtStreamer.Codec.Configuration;

public enum PixelFormatFrame : short
{
    NONE = -1,
    /// <summary>planar YUV 4:2:0, 12bpp, (1 Cr &amp; Cb sample per 2x2 Y samples)</summary>
    YUV420P = 0,

    /// <summary>packed YUV 4:2:2, 16bpp, Y0 Cb Y1 Cr</summary>
    YUYV422 = 1,

    /// <summary>packed RGB 8:8:8, 24bpp, RGBRGB...</summary>
    RGB24 = 2,

    /// <summary>packed RGB 8:8:8, 24bpp, BGRBGR...</summary>
    BGR24 = 3,

    /// <summary>planar YUV 4:2:2, 16bpp, (1 Cr &amp; Cb sample per 2x1 Y samples)</summary>
    YUV422P = 4,

    /// <summary>planar YUV 4:4:4, 24bpp, (1 Cr &amp; Cb sample per 1x1 Y samples)</summary>
    YUV444P = 5,

    /// <summary>Y , 8bpp</summary>
    GRAY8 = 8,

    /// <summary>planar YUV 4:2:0, 12bpp, (1 Cr &amp; Cb sample per 2x2 Y samples)</summary>
    YUVJ420P = 12,

    /// <summary>packed YUV 4:2:2, 16bpp, Cb Y0 Cr Y1</summary>
    UYVY422 = 15,

    /// <summary>packed RGB 3:3:2, 8bpp, (msb)2B 3G 3R(lsb)</summary>
    BGR8 = 17,

    /// <summary>packed RGB 3:3:2, 8bpp, (msb)2R 3G 3B(lsb)</summary>
    RGB8 = 20,

    /// <summary>planar YUV 4:2:0, 12bpp, 1 plane for Y and 1 plane for the UV components, which are interleaved (first byte U and the following byte V)</summary>
    NV12 = 23,
    /// <summary>as above, but U and V bytes are swapped</summary>
    NV21 = 24,

    /// <summary>packed RGBA 8:8:8:8, 32bpp, RGBARGBA...</summary>
    RGBA = 26,

    /// <summary>packed BGRA 8:8:8:8, 32bpp, BGRABGRA...</summary>
    BGRA = 28,

    /// <summary>Y , 16bpp, big-endian</summary>
    GRAY16BE = 29,
    /// <summary>Y , 16bpp, little-endian</summary>
    GRAY16LE = 30,

    /// <summary>RGB 5:6:5, 16bpp, (msb) 5R 6G 5B(lsb), big-endian</summary>
    RGB565BE = 36,
    /// <summary>RGB 5:6:5, 16bpp, (msb) 5R 6G 5B(lsb), little-endian</summary>
    RGB565LE = 37,

    /// <summary>packed BGR 5:6:5, 16bpp, (msb) 5B 6G 5R(lsb), big-endian</summary>
    BGR565BE = 40,
    /// <summary>packed BGR 5:6:5, 16bpp, (msb) 5B 6G 5R(lsb), little-endian</summary>
    BGR565LE = 41,

    /// <summary>packed YUV 4:2:2, 16bpp, Y0 Cr Y1 Cb</summary>
    YVYU422 = 108,

    /// <summary>16 bits gray, 16 bits alpha (big-endian)</summary>
    YA16BE = 109,
    /// <summary>16 bits gray, 16 bits alpha (little-endian)</summary>
    YA16LE = 110,

    /// <summary>Y , 12bpp, big-endian</summary>
    GRAY12BE = 166,
    /// <summary>Y , 12bpp, little-endian</summary>
    GRAY12LE = 167,
    GRAY10BE = 168,
    /// <summary>Y , 10bpp, little-endian</summary>
    GRAY10LE = 169,



    //formats for zip compressed (original_PixelFormat + 1000)
    ZIP_YUV420P = 1000,
    ZIP_YUYV422 = 1001,
    ZIP_BGR24 = 1003,
    ZIP_YUV422P = 1004,
    ZIP_YUV444P = 1005,
    ZIP_GRAY8 = 1008,
    ZIP_YUVJ420P = 1012,
    ZIP_UYVY422 = 1015,
    ZIP_BGR8 = 1017,
    ZIP_RGB8 = 1020,
    ZIP_NV12 = 1023,
    ZIP_NV21 = 1024,
    ZIP_RGBA = 1026,
    ZIP_BGRA = 1028,
    ZIP_GRAY16BE = 1029,
    ZIP_GRAY16LE = 1030,
    ZIP_YVYU422 = 1108,
    ZIP_YA16BE = 1109,
    ZIP_YA16LE = 1110,
    ZIP_GRAY12BE = 1166,
    ZIP_GRAY12LE = 1167,
    ZIP_GRAY10BE = 1168,
    ZIP_GRAY10LE = 1169,
}