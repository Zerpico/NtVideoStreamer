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
            var url = BuildExternalUrl(option, endpoints);
            if (url is null)
            {
                continue;
            }

            links.Add(new PlaybackLink(option.Transport, option.Container, url, BuildMime(option)));
        }

        return links;
    }

    public static string? BuildPlaybackUrl(
        PlaybackOptionResponse option,
        ServerEndpointsResponse? endpoints,
        Uri serverBaseAddress)
    {
        if (option.Transport == StreamTransport.Ws)
            return BuildWebSocketUrl(serverBaseAddress, option.Path);

        return BuildExternalUrl(option, endpoints);
    }

    public static string? BuildExternalUrl(PlaybackOptionResponse option, ServerEndpointsResponse? endpoints)
    {
        if (endpoints is null ||
            !Uri.TryCreate(endpoints.ExternalBaseUrl, UriKind.Absolute, out Uri? externalBase))
        {
            return null;
        }

        var protocol = endpoints.Protocols.FirstOrDefault(item => item.Name == option.Transport);
        if (protocol is null || string.IsNullOrEmpty(protocol.Scheme))
        {
            return null;
        }

        var path = protocol.Name == StreamTransport.Http
            ? JoinPath(externalBase.AbsolutePath, option.Path)
            : option.Path;

        var builder = new UriBuilder(externalBase)
        {
            Scheme = protocol.Name == StreamTransport.Http
                ? externalBase.Scheme
                : protocol.Scheme,
            Path = path,
            Query = string.Empty,
            Fragment = string.Empty
        };

        if (protocol.Name == StreamTransport.Rtsp)
            builder.Port = protocol.Port;

        return builder.Uri.AbsoluteUri;
    }

    public static IReadOnlyList<PlaybackLink> BuildExternalLinks(
        PlaybackOptionsResponse? options, ServerEndpointsResponse? endpoints)
    {
        return BuildLinks(options, endpoints)
            .Where(link => AllowedLinkTransports.Contains(link.Transport))
            .ToArray();
    }

    private static string BuildWebSocketUrl(Uri serverBaseAddress, string path)
    {
        var builder = new UriBuilder(serverBaseAddress)
        {
            Scheme = serverBaseAddress.Scheme switch
            {
                "http" => "ws",
                "https" => "wss",
                "ws" or "wss" => serverBaseAddress.Scheme,
                _ => throw new ArgumentException("Playback server URL must use HTTP(S) or WS(S).", nameof(serverBaseAddress))
            },
            Path = JoinPath(serverBaseAddress.AbsolutePath, path),
            Query = string.Empty,
            Fragment = string.Empty
        };

        return builder.Uri.AbsoluteUri;
    }

    private static string JoinPath(string basePath, string path) =>
        $"/{string.Join('/', new[] { basePath, path }.SelectMany(value => value.Split('/', StringSplitOptions.RemoveEmptyEntries)))}";

    private static string? BuildMime(PlaybackOptionResponse option)
    {
        if (option.Container is not { } container)
        {
            return null;
        }

        var baseType = container == StreamContainer.Fmp4 ? "video/mp4" : "video/webm";
        var codecs = (option.Tracks ?? [])
            .Select(track => track.CodecHint)
            .Where(hint => !string.IsNullOrWhiteSpace(hint))
            .ToArray();

        return codecs.Length == 0 ? baseType : $"{baseType}; codecs=\"{string.Join(',', codecs)}\"";
    }
}
