using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Helpers;

/// <summary>
/// Кандидат на воспроизведение: конкретный способ доставки + поднабор его треков.
/// Браузер проверяет <see cref="MimeHint"/> через <c>MediaSource.isTypeSupported</c> и
/// подключается к <see cref="Option"/> с параметром <c>?tracks=</c>.
/// </summary>
public sealed record PlaybackCandidate(
    PlaybackOptionResponse Option,
    IReadOnlyList<int> TrackIndices,
    string? MimeHint)
{
    public string SelectionKey => string.Join(",", TrackIndices);

    /// <summary>Треки, реально входящие в этот вариант (а не все треки способа доставки).</summary>
    private IEnumerable<PlaybackTrackResponse> SelectedTracks =>
        TrackIndices.Count == 0
            ? Option.Tracks
            : Option.Tracks.Where(t => TrackIndices.Contains(t.Index));

    public bool HasVideo => SelectedTracks.Any(IsVideo);

    public bool HasAudio => SelectedTracks.Any(IsAudio);

    private static bool IsVideo(PlaybackTrackResponse t) =>
        string.Equals(t.MediaType, "video", StringComparison.OrdinalIgnoreCase);

    private static bool IsAudio(PlaybackTrackResponse t) =>
        string.Equals(t.MediaType, "audio", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Строит упорядоченный список кандидатов из ответа <c>/playback</c>. Порядок отражает
/// клиентские предпочтения: сначала способы с видео, затем по контейнеру (WebM → fMP4);
/// внутри способа — полный набор, затем видео-только, затем аудио-только. Браузер берёт
/// первый кандидат, чей MIME он умеет играть, поэтому неподдерживаемое аудио отбрасывается
/// без потери видео.
/// </summary>
public static class PlaybackCandidateSelector
{
    private static readonly string[] ContainerPreference = { "webm", "fmp4" };

    public static IReadOnlyList<PlaybackCandidate> Build(IReadOnlyList<PlaybackOptionResponse>? options)
    {
        if (options is null || options.Count == 0)
            return Array.Empty<PlaybackCandidate>();

        // В браузере через MSE играются только WebSocket-способы (fMP4/WebM).
        var mse = options
            .Where(o => string.Equals(o.Transport, "ws", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (mse.Count == 0)
            return Array.Empty<PlaybackCandidate>();

        var candidates = new List<PlaybackCandidate>();
        foreach (var option in mse)
            candidates.AddRange(Variants(option));

        // Приоритет — по покрытию (видео+аудио > только видео > только аудио), а между
        // вариантами с одинаковым покрытием — по предпочтению контейнера (WebM → fMP4).
        // Иначе video-only из «любимого» контейнера перебил бы видео+аудио из другого.
        return candidates
            .OrderByDescending(CoverageScore)
            .ThenBy(c => ContainerRank(c.Option.Container))
            .ToList();
    }

    private static int CoverageScore(PlaybackCandidate candidate) =>
        (candidate.HasVideo ? 2 : 0) + (candidate.HasAudio ? 1 : 0);

    private static IEnumerable<PlaybackCandidate> Variants(PlaybackOptionResponse option)
    {
        var tracks = option.Tracks ?? Array.Empty<PlaybackTrackResponse>();
        if (tracks.Count == 0)
        {
            // Сервер без per-track метаданных: один кандидат, набор не задаём (сервер сам
            // решит, что доставлять), MIME пробуем по списку Codecs.
            yield return new PlaybackCandidate(option, Array.Empty<int>(), BuildMime(option.Container, option.Codecs));
            yield break;
        }

        var all = tracks.Select(t => t.Index).ToArray();
        var video = tracks.Where(IsVideo).Select(t => t.Index).ToArray();
        var audio = tracks.Where(IsAudio).Select(t => t.Index).ToArray();

        yield return Make(option, tracks, all);

        // Деградация имеет смысл только когда есть и видео, и аудио.
        if (video.Length > 0 && audio.Length > 0)
        {
            yield return Make(option, tracks, video);
            yield return Make(option, tracks, audio);
        }
    }

    private static PlaybackCandidate Make(
        PlaybackOptionResponse option, IReadOnlyList<PlaybackTrackResponse> tracks, int[] indices)
    {
        var hints = indices
            .Select(i => tracks.First(t => t.Index == i))
            .Select(t => CodecHint(option.Container, t.CodecType))
            .ToList();

        var mime = hints.Any(h => h is null) ? null : BuildMime(option.Container, hints!);
        return new PlaybackCandidate(option, indices, mime);
    }

    private static string BuildMime(string? container, IReadOnlyList<string> codecs)
    {
        var baseType = string.Equals(container, "webm", StringComparison.OrdinalIgnoreCase)
            ? "video/webm"
            : "video/mp4";

        return codecs.Count == 0 ? baseType : $"{baseType}; codecs=\"{string.Join(",", codecs)}\"";
    }

    private static int ContainerRank(string? container)
    {
        for (int i = 0; i < ContainerPreference.Length; i++)
            if (string.Equals(container, ContainerPreference[i], StringComparison.OrdinalIgnoreCase))
                return i;
        return ContainerPreference.Length;
    }

    private static bool IsVideo(PlaybackTrackResponse t) =>
        string.Equals(t.MediaType, "video", StringComparison.OrdinalIgnoreCase);

    private static bool IsAudio(PlaybackTrackResponse t) =>
        string.Equals(t.MediaType, "audio", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Репрезентативная RFC 6381-строка для пробы <c>isTypeSupported</c>. Она зависит от контейнера:
    /// в WebM VP9 — это <c>vp9</c>, тогда как в ISOBMFF — <c>vp09.PP.LL.DD</c>; смешение форматов
    /// даёт ложный отказ (и клиент зря деградирует до видео без звука). Для H.264 профиль до первого
    /// SPS неизвестен — берём baseline: если браузер не умеет даже его, видео точно не пойдёт.
    /// Точную проверку всё равно делает <c>addSourceBuffer</c> в рантайме.
    /// </summary>
    private static string? CodecHint(string? container, string? codecType)
    {
        var isWebm = string.Equals(container, "webm", StringComparison.OrdinalIgnoreCase);

        return codecType?.ToUpperInvariant() switch
        {
            "H264" => "avc1.42E01E",
            "HEVC" => "hvc1.1.6.L93.B0",
            "VP8" => "vp8",
            "VP9" => isWebm ? "vp9" : "vp09.00.10.08",
            "AV1" => isWebm ? "av01" : "av01.0.04M.08",
            "AAC" => "mp4a.40.2",
            "MP3" or "MP2" => "mp4a.6B",
            "OPUS" => "opus",
            "VORBIS" => "vorbis",
            _ => null,
        };
    }
}
