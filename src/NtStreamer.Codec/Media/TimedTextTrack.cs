using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// Как интерпретировать полезную нагрузку пакета субтитров.
/// </summary>
public enum SubtitlePayloadKind
{
    /// <summary> Обычный текст в UTF-8. Мьюксер сам обрамит его двухбайтовой длиной. </summary>
    PlainUtf8,

    /// <summary> Готовый mov_text-сэмпл (длина + текст + опциональные боксы). Пишется как есть. </summary>
    Tx3gRaw
}

/// <summary>
/// Дорожка текстовых субтитров. В fMP4 пишется как 3GPP Timed Text (tx3g / mov_text).
///
/// Своей конфигурации у неё нет — ни parameter sets, ни extradata, — поэтому
/// <see cref="IsConfigReady"/> всегда true и трек готов к работе сразу после создания.
/// </summary>
public sealed class TimedTextTrack : SubtitleTrack
{
    public override CodecType CodecType => CodecType.MOV_TEXT;

    /// <summary> В SDP дорожка не отдаётся — RTP-полезной нагрузки для tx3g здесь нет. </summary>
    public override string SdpCodecName => "MOV_TEXT";

    public override bool IsConfigReady => true;

    public SubtitlePayloadKind PayloadKind { get; init; } = SubtitlePayloadKind.PlainUtf8;

    /// <summary>
    /// Размер кадра видео, поверх которого показывается текст. Нужен плееру, чтобы
    /// спозиционировать надпись: переносится в tkhd и в default-text-box sample entry.
    /// Ноль — оставить плееру решать самому.
    /// </summary>
    public int Width { get; init; }

    public int Height { get; init; }

    public TimedTextTrack()
    {
        TimebaseNum = 1;
        TimebaseDen = 1000;
    }

    /// <summary> ISO 639-2/T, три буквы. </summary>
    public void SetLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language) || language.Length != 3)
            return;
        Language = language.ToLowerInvariant();
    }

    public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
}
