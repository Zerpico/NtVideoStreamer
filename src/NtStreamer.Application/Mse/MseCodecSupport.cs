using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Единый источник правды: какие кодеки реально воспроизводятся в браузере через
/// fMP4 + MSE. Используется муксер-подписчиком (какие треки муксить), эндпоинтом
/// (что сообщить плееру) и DTO-маппером (флаг PlayableInBrowser).
///
/// MJPEG/MPEG2/MPEG4/VP8/VVC исключены намеренно: ни один браузер не декодирует их
/// через MSE в контейнере ISO-BMFF (VP8 — только WebM). VP9 работает в Chrome/Chromium.
/// </summary>
public static class MseCodecSupport
{
    public static bool IsVideoPlayable(CodecType codec) =>
        codec is CodecType.H264 or CodecType.HEVC or CodecType.VP9;

    public static bool IsAudioPlayable(CodecType codec) =>
        codec is CodecType.AAC or CodecType.OPUS;

    public static bool IsCodecPlayable(CodecType codec) =>
        IsVideoPlayable(codec) || IsAudioPlayable(codec);

    public static bool IsCodecPlayable(MediaTrack track) => IsCodecPlayable(track.CodecType);
}
