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
}
