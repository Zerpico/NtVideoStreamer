using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Helpers;

/// <summary>
/// Ссылки для внешних плееров (RTSP и т.п.) — не для встроенного MSE-плеера.
/// Выбор варианта для браузера выполняет <see cref="PlaybackCandidateSelector"/>.
/// </summary>
public static class PlaybackOptionSelector
{
    public static IReadOnlyList<PlaybackOptionResponse> ExternalLinks(IReadOnlyList<PlaybackOptionResponse>? options) =>
        options?.Where(o => !string.Equals(o.Transport, "ws", StringComparison.OrdinalIgnoreCase)).ToList()
        ?? (IReadOnlyList<PlaybackOptionResponse>)Array.Empty<PlaybackOptionResponse>();
}
