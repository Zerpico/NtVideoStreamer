using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Shared.Formatting;

public sealed record PlaybackLinkInfo(string Name, string Url);

public static class PlaybackLinks
{
    public static IReadOnlyList<PlaybackLinkInfo> Build(PlaybackOptionsResponse? options, ServerEndpointsResponse? endpoints)
    {
        if (options is null || endpoints is null || !Uri.TryCreate(endpoints.ExternalBaseUrl, UriKind.Absolute, out var baseUri))
            return [];

        var links = new List<PlaybackLinkInfo>();
        foreach (var option in options.Options)
        {
            if (option.Transport is not (StreamTransport.Rtsp or StreamTransport.Http or StreamTransport.Rtmp))
                continue;
            var protocol = endpoints.Protocols.FirstOrDefault(p => p.Name == option.Transport);
            if (protocol is null || string.IsNullOrWhiteSpace(protocol.Scheme))
                continue;

            var path = option.Transport == StreamTransport.Http
                ? JoinPath(baseUri.AbsolutePath, option.Path)
                : option.Path;
            var builder = new UriBuilder(baseUri)
            {
                Scheme = option.Transport == StreamTransport.Http ? baseUri.Scheme : protocol.Scheme,
                Path = path,
                Query = "",
                Fragment = ""
            };
            if (option.Transport is StreamTransport.Rtsp or StreamTransport.Rtmp)
                builder.Port = protocol.Port;
            links.Add(new PlaybackLinkInfo(GetLabel(option), builder.Uri.AbsoluteUri));
        }
        return links;
    }

    private static string GetLabel(PlaybackOptionResponse option)
    {
        if (option.Transport != StreamTransport.Http)
            return option.Transport.ToString().ToUpperInvariant();

        var id = option.Id;
        var separator = id.IndexOf('-');
        var protocol = separator > 0 ? id[..separator] : id;
        return string.IsNullOrWhiteSpace(protocol)
            ? StreamTransport.Http.ToString().ToUpperInvariant()
            : protocol.ToUpperInvariant();
    }

    private static string JoinPath(string left, string right) =>
        "/" + string.Join('/', new[] { left, right }.SelectMany(p => p.Split('/', StringSplitOptions.RemoveEmptyEntries)));
}
