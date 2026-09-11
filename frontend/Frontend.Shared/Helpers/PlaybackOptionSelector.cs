using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Helpers;

/// <summary>
/// Выбор способа воспроизведения из тех, что предложил сервер (<c>/channels/{path}/playback</c>).
///
/// Ответственности разделены: сервер знает, ЧТО он умеет отдать; клиент знает, ЧТО он умеет
/// воспроизвести. Здесь — только клиентская часть: какие транспорты/контейнеры доступны
/// браузеру и в каком порядке они предпочтительны.
/// </summary>
public static class PlaybackOptionSelector
{
    /// <summary>
    /// Предпочтения браузера по контейнерам (по убыванию). WebM идёт раньше fMP4:
    /// VP8/VP9 играют в WebM кросс-браузерно, тогда как VP9-в-fMP4 — только в Chrome.
    /// Порядок влияет лишь на случай, когда канал доступен сразу в нескольких контейнерах.
    /// </summary>
    private static readonly string[] ContainerPreference = { "webm", "fmp4" };

    /// <summary>
    /// Первый подходящий для браузера способ либо null, если сервер не предложил ничего,
    /// что браузер умеет играть.
    /// </summary>
    /// <param name="options">Способы, предложенные сервером.</param>
    /// <param name="tracks">
    /// Треки канала (для оценки покрытия): способ, который не отдаёт видео-трек,
    /// хуже способа, который отдаёт всё — иначе для H.264+Opus победил бы «аудио-only» webm.
    /// </param>
    public static PlaybackOptionResponse? SelectForBrowser(
        IReadOnlyList<PlaybackOptionResponse>? options,
        IReadOnlyList<TrackInfoResponse>? tracks = null)
    {
        if (options is null || options.Count == 0)
            return null;

        // В браузере через MSE играются только WebSocket-способы (fMP4/WebM).
        // RTSP и прочие — для внешних плееров.
        var mseOptions = options
            .Where(o => string.Equals(o.Transport, "ws", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (mseOptions.Count == 0)
            return null;

        // Способ, не покрывающий ни один видеотрек канала, — крайний: он даёт звук без картинки.
        bool hasVideoTracks = tracks?.Any(t => t is VideoTrackInfoResponse) ?? false;

        PlaybackOptionResponse? full = null, withVideo = null;
        foreach (var container in ContainerPreference)
        {
            foreach (var option in mseOptions)
            {
                if (!string.Equals(option.Container, container, StringComparison.OrdinalIgnoreCase))
                    continue;

                full ??= CoversAllTracks(option, tracks) ? option : null;
                withVideo ??= !hasVideoTracks || CoversVideo(option, tracks) ? option : null;
            }
        }

        // 1) полное покрытие всех треков, 2) вариант с видео, 3) первый предложенный —
        // браузер сам отклонит его по isTypeSupported, если не умеет.
        return full ?? withVideo ?? mseOptions[0];
    }

    private static bool CoversAllTracks(PlaybackOptionResponse option, IReadOnlyList<TrackInfoResponse>? tracks)
    {
        if (tracks is null || tracks.Count == 0)
            return true;

        return tracks.All(t => ContainsCodec(option, t.CodecType));
    }

    private static bool CoversVideo(PlaybackOptionResponse option, IReadOnlyList<TrackInfoResponse>? tracks)
    {
        var videos = tracks?.OfType<VideoTrackInfoResponse>().ToList();
        if (videos is null || videos.Count == 0)
            return true;

        return videos.Any(t => ContainsCodec(option, t.CodecType));
    }

    private static bool ContainsCodec(PlaybackOptionResponse option, string codecType) =>
        option.Codecs?.Any(c => string.Equals(c, codecType, StringComparison.OrdinalIgnoreCase)) ?? false;

    /// <summary>Ссылки для внешних плееров (RTSP и т.п.) — не для встроенного плеера.</summary>
    public static IReadOnlyList<PlaybackOptionResponse> ExternalLinks(IReadOnlyList<PlaybackOptionResponse>? options) =>
        options?.Where(o => !string.Equals(o.Transport, "ws", StringComparison.OrdinalIgnoreCase)).ToList()
        ?? (IReadOnlyList<PlaybackOptionResponse>)Array.Empty<PlaybackOptionResponse>();
}
