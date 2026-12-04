namespace NtStreamer.SDK.Models;

/// <summary>
/// Тип медиа-трека (клиентский контракт); зеркалит серверный NtStreamer.Core.Models.MediaType.
/// </summary>
public enum MediaType
{
    None,
    Video,
    Audio,
    Subtitle,
}

/// <summary>
/// Формат сырого кадра (клиентский контракт); зеркалит серверный NtStreamer.Core.Models.FramePixelFormat.
/// </summary>
public enum PixelFormat
{
    Unknown,
    YUV420P,
    YUYV422,
    RGB24,
    BGR24,
    YUV422P,
    YUV444P,
    GRAY8,
    YUVJ420P,
    UYVY422,
    BGR8,
    RGB8,
    NV12,
    NV21,
    ARGB,
    RGBA,
    BGRA,
    GRAY16BE,
    GRAY16LE,
    RGB565BE,
    RGB565LE,
    RGB555LE,
    BGR565BE,
    BGR565LE,
    RGBA64LE,
    YVYU422,
    YA16BE,
    YA16LE,
    BGR0,
    P010LE,
    GRAY12BE,
    GRAY12LE,
    GRAY10BE,
    GRAY10LE,
}

/// <summary>
/// Кодеки, которые сервер может отдать клиенту; остальное маппится в Unknown
/// </summary>
public enum CodecType
{
    None = 0,
    Unknown = 1,

    // Video
    H264,
    HEVC,
    VVC,
    VP8,
    VP9,
    AV1,
    MPEG1VIDEO,
    MPEG2VIDEO,
    MPEG4,
    MJPEG,

    // Audio
    AAC,
    MP3,
    MP2,
    OPUS,
    VORBIS,
    FLAC,
    AC3,
    EAC3,
    DTS,
    PCM_ALAW,
    PCM_MULAW,
    PCM_S16LE,
    PCM_S16BE,
    ADPCM_G722,
    ADPCM_G726,
    ADPCM_G726LE,
    GSM,

    // Subtitle
    MOV_TEXT,
    SUBRIP,
    WEBVTT,

    // Сырой PCM с устройств захвата
    PCM_U8,
    PCM_S24LE,
    PCM_S32LE,
    PCM_F32LE,
    PCM_F64LE,
}
