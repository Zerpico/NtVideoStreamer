namespace NtStreamer.Core.Models;

/// <summary>
/// Единый источник правды о том, что умеет каждый контейнер: какие кодеки доставляет,
/// базовый MIME и RFC 6381-строки. Используется муксерами, провайдерами доставки и
/// (для подсказок браузеру) HTTP-слоем — вместо разрозненных switch'ей по коду.
/// </summary>
public static class StreamCodecCatalog
{
    /// <summary>Доставляет ли контейнер данный кодек.</summary>
    public static bool CanDeliver(StreamContainer container, CodecType codec) => container switch
    {
        StreamContainer.Fmp4 => codec is
            CodecType.H264 or CodecType.HEVC or CodecType.VP9 or
            CodecType.AAC or CodecType.OPUS or CodecType.MP3 or CodecType.MP2,
        StreamContainer.Webm => codec is
            CodecType.VP8 or CodecType.VP9 or CodecType.OPUS or CodecType.VORBIS,
        _ => false,
    };

    /// <summary>Базовый MIME контейнера для MediaSource.</summary>
    public static string MimeType(StreamContainer container) => container switch
    {
        StreamContainer.Webm => "video/webm",
        _ => "video/mp4",
    };

    /// <summary>
    /// Репрезентативная RFC 6381-строка для предварительной пробы
    /// <c>MediaSource.isTypeSupported</c> на клиенте. Для H.264 профиль до первого SPS
    /// неизвестен — берём baseline.
    /// </summary>
    public static string? TryGetCodecHint(StreamContainer container, CodecType codec)
    {
        var isWebm = container == StreamContainer.Webm;

        return codec switch
        {
            CodecType.H264 => "avc1.42E01E",
            CodecType.HEVC => "hvc1.1.6.L93.B0",
            CodecType.VP8 => "vp8",
            CodecType.VP9 => isWebm ? "vp9" : "vp09.00.10.08",
            CodecType.AV1 => isWebm ? "av01" : "av01.0.04M.08",
            CodecType.AAC => "mp4a.40.2",
            CodecType.MP3 or CodecType.MP2 => "mp4a.6B",
            CodecType.OPUS => "opus",
            CodecType.VORBIS => "vorbis",
            _ => null,
        };
    }

    /// <summary>
    /// Точная RFC 6381-строка для трека, известная без разбора битстрима (аудио и
    /// VP8/VP9 в WebM). Для видео в fMP4 (профиль/SPS) — null: строку строит муксер.
    /// </summary>
    public static string? TryGetStaticCodecString(StreamContainer container, CodecType codec)
    {
        if (container == StreamContainer.Webm)
        {
            return codec switch
            {
                CodecType.VP8 => "vp8",
                CodecType.VP9 => "vp9",
                CodecType.OPUS => "opus",
                CodecType.VORBIS => "vorbis",
                _ => null,
            };
        }

        return codec switch
        {
            CodecType.AAC => "mp4a.40.2",
            CodecType.OPUS => "opus",
            CodecType.MP3 or CodecType.MP2 => "mp4a.6B",
            _ => null,
        };
    }
}
