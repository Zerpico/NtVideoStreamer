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
    public static PlaybackOptionResponse? SelectForBrowser(IReadOnlyList<PlaybackOptionResponse>? options)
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

        foreach (var container in ContainerPreference)
        {
            var match = mseOptions.FirstOrDefault(o =>
                string.Equals(o.Container, container, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        // Неизвестный контейнер — пробуем первый предложенный: браузер сам отклонит
        // его по isTypeSupported, если не умеет.
        return mseOptions[0];
    }

    /// <summary>Ссылки для внешних плееров (RTSP и т.п.) — не для встроенного плеера.</summary>
    public static IReadOnlyList<PlaybackOptionResponse> ExternalLinks(IReadOnlyList<PlaybackOptionResponse>? options) =>
        options?.Where(o => !string.Equals(o.Transport, "ws", StringComparison.OrdinalIgnoreCase)).ToList()
        ?? (IReadOnlyList<PlaybackOptionResponse>)Array.Empty<PlaybackOptionResponse>();
}
