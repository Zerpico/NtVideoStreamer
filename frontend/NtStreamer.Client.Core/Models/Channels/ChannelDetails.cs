using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Готовый к отображению снимок канала: дорожки, подробности источника и подписчики. Собирается из
/// <see cref="ChannelInfoResponse"/> и <see cref="ChannelMetricsResponse"/>, чтобы View биндился на
/// простой контракт, а не на сырые ответы API и конвертеры.
/// </summary>
public sealed record ChannelDetails(
    IReadOnlyList<TrackRow> Tracks,
    IReadOnlyList<SourceRow> SourceRows,
    IReadOnlyList<SubscriberMetricsResponse> Subscribers);

/// <summary>Строка таблицы дорожек: номер, имя кодека и параметры одной строкой.</summary>
public sealed record TrackRow(int Index, string Codec, string Details)
{
    public static TrackRow From(TrackInfoResponse track)
    {
        return new TrackRow(
            track.Index,
            track.CodecType.ToString(),
            Describe(track));
    }

    private static string Describe(TrackInfoResponse track)
    {
        return track switch
        {
            VideoTrackInfoResponse video => FormatHelpers.FormatVideoDetails(video.Width, video.Height, video.FrameRate),
            AudioTrackInfoResponse audio => FormatHelpers.FormatAudioDetails(audio.SampleRate, audio.Channels),
            _ => track.SdpCodecName
        };
    }
}

/// <summary>
/// Строка таблицы источника: подпись слева и значение справа. Значение - набор строк (<see cref="ValueLine"/>),
/// каждая со своим набором сегментов. Это даёт единый вид для всех источников: заголовок (имя файла /
/// паттерн генератора / имя камеры) и по строке на каждую исходную дорожку (цветной кодек + детали).
/// </summary>
public sealed record SourceRow(string Label, IReadOnlyList<ValueLine> Lines)
{
    /// <summary>Строка с единственным обычным значением (битрейт, тип источника и т.п.).</summary>
    public static SourceRow Text(string label, string value)
    {
        return new SourceRow(label, [new ValueLine([new CellSpan(value)])]);
    }
}

/// <summary>Одна визуальная строка значения: набор сегментов, переносится при нехватке ширины.</summary>
public sealed record ValueLine(IReadOnlyList<CellSpan> Spans);

/// <summary>Оформление сегмента значения строки источника.</summary>
public enum CellTone
{
    Normal,
    Strong,
    Muted,
    Video,
    Audio
}

/// <summary>Сегмент значения: текст и его оформление. Классы для XAML выведены из <see cref="Tone"/>.</summary>
public sealed record CellSpan(string Text, CellTone Tone = CellTone.Normal)
{
    public bool IsStrong => Tone is CellTone.Strong;
    public bool IsMuted => Tone is CellTone.Muted;
    public bool IsVideo => Tone is CellTone.Video;
    public bool IsAudio => Tone is CellTone.Audio;
}
