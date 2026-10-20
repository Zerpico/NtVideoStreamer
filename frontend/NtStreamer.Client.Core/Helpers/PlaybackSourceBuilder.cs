using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

public static class PlaybackSourceBuilder
{
    private static readonly HashSet<StreamTransport> AllowedLinkTransports =
    [
        StreamTransport.Rtsp,
        StreamTransport.Http,
        StreamTransport.Rtmp
    ];

    public static IReadOnlyList<PlaybackLink> BuildLinks(
        PlaybackOptionsResponse? options, ServerEndpointsResponse? endpoints)
    {
        if (options is null || endpoints is null)
        {
            return [];
        }

        var links = new List<PlaybackLink>();
        foreach (var option in options.Options)
        {
            var protocol = endpoints.Protocols.FirstOrDefault(item => item.Name == option.Transport);
            if (protocol is null || string.IsNullOrEmpty(protocol.Scheme))
            {
                continue;
            }

            var url = $"{protocol.Scheme}://{endpoints.Host}:{protocol.Port}{option.Path}";
            links.Add(new PlaybackLink(option.Transport, option.Container, url, BuildMime(option)));
        }

        return links;
    }

    public static IReadOnlyList<PlaybackLink> BuildExternalLinks(
        PlaybackOptionsResponse? options, ServerEndpointsResponse? endpoints)
    {
        return BuildLinks(options, endpoints)
            .Where(link => AllowedLinkTransports.Contains(link.Transport))
            .ToArray();
    }

    public static IReadOnlyList<PlayerSource> Build(
        PlaybackOptionsResponse? options, ServerEndpointsResponse? endpoints)
    {
        return BuildLinks(options, endpoints)
            .Select(link => new PlayerSource(link.Transport, link.Url, link.Mime))
            .ToArray();
    }

    private static string? BuildMime(PlaybackOptionResponse option)
    {
        if (option.Container is not { } container)
        {
            return null;
        }

        var baseType = container == StreamContainer.Fmp4 ? "video/mp4" : "video/webm";
        var codecs = option.Tracks
            .Select(track => track.CodecHint)
            .Where(hint => !string.IsNullOrWhiteSpace(hint))
            .ToArray();

        return codecs.Length == 0 ? baseType : $"{baseType}; codecs=\"{string.Join(',', codecs)}\"";
    }
}
