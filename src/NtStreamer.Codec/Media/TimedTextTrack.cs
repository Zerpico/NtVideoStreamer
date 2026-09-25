using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>Как интерпретировать payload пакета субтитров.</summary>
public enum SubtitlePayloadKind
{
    // Обычный текст UTF-8. Мьюксер сам обрамит двухбайтовой длиной.
    PlainUtf8,

    // Готовый mov_text-сэмпл (длина + текст + опциональные боксы). Пишется как есть.
    Tx3gRaw
}

/// <summary>
/// Дорожка текстовых субтитров; в fMP4 пишется как 3GPP Timed Text (tx3g / mov_text).
/// Своей конфигурации нет (ни parameter sets, ни extradata), поэтому IsConfigReady всегда true.
/// </summary>
public sealed class TimedTextTrack : SubtitleTrack
{
    public override CodecType CodecType => CodecType.MOV_TEXT;

    // В SDP дорожка не отдаётся - RTP-полезной нагрузки для tx3g здесь нет.
    public override string SdpCodecName => "MOV_TEXT";

    public override bool IsConfigReady => true;

    public SubtitlePayloadKind PayloadKind { get; init; } = SubtitlePayloadKind.PlainUtf8;

    // Размер кадра видео под текстом: идёт в tkhd и default-text-box sample entry, чтобы плеер
    // мог спозиционировать надпись. Ноль - пусть плеер решает сам.
    public int Width { get; init; }

    public int Height { get; init; }

    public TimedTextTrack()
    {
        TimebaseNum = 1;
        TimebaseDen = 1000;
    }

    /// <summary>ISO 639-2/T, три буквы.</summary>
    public void SetLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language) || language.Length != 3)
            return;
        Language = language.ToLowerInvariant();
    }

    public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
}
