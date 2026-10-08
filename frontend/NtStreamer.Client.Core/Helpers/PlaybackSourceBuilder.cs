using System.Collections.Generic;
using System.Linq;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

/// <summary>
/// Собирает кандидатов <see cref="PlayerSource"/> из способов воспроизведения сервера и его
/// сетевых точек входа: {scheme}://{host}:{port}{path}. Для MSE дополнительно строит MIME
/// с codec-строкой из подсказок треков, чтобы браузер мог проверить MediaSource.isTypeSupported
/// до подключения и выбрать между fMP4 и WebM.
/// </summary>
public static class PlaybackSourceBuilder
{
    public static IReadOnlyList<PlayerSource> Build(
        PlaybackOptionsResponse? options, ServerEndpointsResponse? endpoints)
    {
        if (options is null || endpoints is null)
            return [];

        var sources = new List<PlayerSource>();
        foreach (var option in options.Options)
        {
            var protocol = endpoints.Protocols.FirstOrDefault(p => p.Name == option.Transport);
            if (protocol is null || string.IsNullOrEmpty(protocol.Scheme))
                continue;

            var url = $"{protocol.Scheme}://{endpoints.Host}:{protocol.Port}{option.Path}";
            sources.Add(new PlayerSource(option.Transport, url, BuildMime(option)));
        }

        return sources;
    }

    /// <summary>MIME для MediaSource по контейнеру и RFC 6381-подсказкам треков.</summary>
    private static string? BuildMime(PlaybackOptionResponse option)
    {
        if (option.Container is not { } container)
            return null;

        var baseType = container == StreamContainer.Fmp4 ? "video/mp4" : "video/webm";
        var codecs = option.Tracks
            .Select(track => track.CodecHint)
            .Where(hint => !string.IsNullOrWhiteSpace(hint))
            .ToArray();

        return codecs.Length == 0 ? baseType : $"{baseType}; codecs=\"{string.Join(',', codecs)}\"";
    }
}
