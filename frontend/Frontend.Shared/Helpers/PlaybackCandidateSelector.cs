using NtStreamer.SDK.Models;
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

    public bool HasVideo => SelectedTracks.Any(t => t.MediaType == MediaType.Video);

    public bool HasAudio => SelectedTracks.Any(t => t.MediaType == MediaType.Audio);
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
    private static readonly StreamContainer[] ContainerPreference = { StreamContainer.Webm, StreamContainer.Fmp4 };

    public static IReadOnlyList<PlaybackCandidate> Build(IReadOnlyList<PlaybackOptionResponse>? options)
    {
        if (options is null || options.Count == 0)
            return Array.Empty<PlaybackCandidate>();

        // В браузере через MSE играются только WebSocket-способы (fMP4/WebM).
        var mse = options
            .Where(o => o.Transport == StreamTransport.Ws)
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
            // Сервер без per-track метаданных: набор не задаём (сервер сам решит, что
            // доставлять), MIME неизвестен — кандидат используется как запасной.
            yield return new PlaybackCandidate(option, Array.Empty<int>(), MimeHint: null);
            yield break;
        }

        var all = tracks.Select(t => t.Index).ToArray();
        var video = tracks.Where(t => t.MediaType == MediaType.Video).Select(t => t.Index).ToArray();
        var audio = tracks.Where(t => t.MediaType == MediaType.Audio).Select(t => t.Index).ToArray();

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
        // RFC 6381-хинты считает сервер (StreamCodecCatalog), клиент строки не строит.
        var hints = indices
            .Select(i => tracks.First(t => t.Index == i))
            .Select(t => t.CodecHint)
            .ToList();

        var mime = hints.Any(h => h is null) ? null : BuildMime(option.Container, hints!);
        return new PlaybackCandidate(option, indices, mime);
    }

    private static string BuildMime(StreamContainer? container, IReadOnlyList<string> codecs)
    {
        var baseType = container == StreamContainer.Webm ? "video/webm" : "video/mp4";

        return codecs.Count == 0 ? baseType : $"{baseType}; codecs=\"{string.Join(",", codecs)}\"";
    }

    private static int ContainerRank(StreamContainer? container)
    {
        for (var i = 0; i < ContainerPreference.Length; i++)
            if (container == ContainerPreference[i])
                return i;
        return ContainerPreference.Length;
    }
}
