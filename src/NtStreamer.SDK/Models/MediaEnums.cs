namespace NtStreamer.SDK.Models;

/// <summary>
/// Тип медиа-трека (клиентский контракт). Зеркалит серверный <c>NtStreamer.Core.Models.MediaType</c>;
/// слой HTTP маппит один в другой.
/// </summary>
public enum MediaType
{
    None,
    Video,
    Audio,
    Subtitle,
}

/// <summary>
/// Кодеки, которые сервер реально может отдать клиенту (клиентский контракт). Полный
/// серверный <c>CodecType</c> — зеркало FFmpeg; сюда попадает поддерживаемый набор,
/// остальное маппится в <see cref="Unknown"/>. На проводе — camelCase-строкой.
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
