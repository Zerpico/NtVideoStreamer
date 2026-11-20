using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Playback;

public sealed record PlaybackLink(
    StreamTransport Transport,
    StreamContainer? Container,
    string Url,
    string? Mime = null)
{
    public string Label => Container switch
    {
        StreamContainer.Fmp4 => "FMP4",
        StreamContainer.Webm => "WEBM",
        _ => Transport.ToString().ToUpperInvariant()
    };
}
