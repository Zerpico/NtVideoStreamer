using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Единый источник правды: какие кодеки сервер умеет муксить в WebM для воспроизведения
/// в браузере через MSE. Аналог <see cref="MseCodecSupport"/>, но для WebM-конвейера.
///
/// VP8/VP9 — основные видеокодеки WebM (VP8 в браузере играет только через WebM, не fMP4).
/// Opus/Vorbis — аудио WebM. AV1 добавится позже (нужен av1C).
/// </summary>
public static class WebmCodecSupport
{
    public static bool IsVideoPlayable(CodecType codec) =>
        codec is CodecType.VP8 or CodecType.VP9;

    public static bool IsAudioPlayable(CodecType codec) =>
        codec is CodecType.OPUS or CodecType.VORBIS;

    public static bool IsCodecPlayable(CodecType codec) =>
        IsVideoPlayable(codec) || IsAudioPlayable(codec);

    public static bool IsCodecPlayable(MediaTrack track) => IsCodecPlayable(track.CodecType);
}
