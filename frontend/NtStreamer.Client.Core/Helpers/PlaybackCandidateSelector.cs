using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

public static class PlaybackCandidateSelector
{
    public static PlaybackPlan Build(
        PlaybackOptionsResponse? options,
        Uri serverBaseAddress,
        ServerEndpointsResponse? endpoints = null)
    {
        ArgumentNullException.ThrowIfNull(serverBaseAddress);
        if (options is null)
        {
            return new PlaybackPlan([]);
        }

        var candidates = new List<PlaybackCandidate>();
        foreach (var option in options.Options)
        {
            var url = PlaybackSourceBuilder.BuildPlaybackUrl(option, endpoints, serverBaseAddress);
            if (url is null)
            {
                continue;
            }

            if (option.Transport == StreamTransport.Ws && option.Container is not null)
            {
                candidates.AddRange(Variants(option, url));
            }
            else
            {
                candidates.Add(new PlaybackCandidate(option, [], url, null));
            }
        }

        var tracks = options.Options
            .SelectMany(option => option.Tracks ?? [])
            .ToArray();
        var videoTrack = tracks.FirstOrDefault(track => track.MediaType == MediaType.Video);

        return new PlaybackPlan(
            candidates
                .OrderByDescending(CoverageScore)
                .ThenBy(ContainerRank)
                .ThenBy(candidate => TransportRank(candidate.Transport))
                .ToArray(),
            videoTrack is not null,
            tracks.Any(track => track.MediaType == MediaType.Audio),
            videoTrack?.CodecType);
    }

    private static IEnumerable<PlaybackCandidate> Variants(PlaybackOptionResponse option, string url)
    {
        var tracks = option.Tracks ?? [];
        if (tracks.Count == 0)
        {
            yield return new PlaybackCandidate(option, [], url, null);
            yield break;
        }

        var all = tracks.Select(track => track.Index).ToArray();
        var video = tracks
            .Where(track => track.MediaType == MediaType.Video)
            .Select(track => track.Index)
            .ToArray();
        var audio = tracks
            .Where(track => track.MediaType == MediaType.Audio)
            .Select(track => track.Index)
            .ToArray();

        yield return Make(option, tracks, all, url);

        if (video.Length > 0 && audio.Length > 0)
        {
            yield return Make(option, tracks, video, url);
            yield return Make(option, tracks, audio, url);
        }
    }

    private static PlaybackCandidate Make(
        PlaybackOptionResponse option,
        IReadOnlyList<PlaybackTrackResponse> tracks,
        int[] indices,
        string baseUrl)
    {
        var selected = indices.Select(index => tracks.First(track => track.Index == index)).ToArray();
        var hints = selected.Select(track => track.CodecHint).ToArray();
        var mime = hints.All(hint => !string.IsNullOrWhiteSpace(hint))
            ? BuildMime(option.Container, hints.Select(hint => hint!).ToArray())
            : null;

        var selection = Uri.EscapeDataString(string.Join(",", indices));
        var url = $"{baseUrl}{(baseUrl.Contains('?') ? '&' : '?')}tracks={selection}";

        return new PlaybackCandidate(option, indices, url, mime);
    }

    private static string BuildMime(StreamContainer? container, IReadOnlyList<string> hints)
    {
        var baseType = container == StreamContainer.Webm ? "video/webm" : "video/mp4";
        return $"{baseType}; codecs=\"{string.Join(',', hints)}\"";
    }

    private static int CoverageScore(PlaybackCandidate candidate) =>
        (candidate.HasVideo ? 2 : 0) + (candidate.HasAudio ? 1 : 0);

    private static int ContainerRank(PlaybackCandidate candidate)
    {
        var preferWebm = candidate.VideoCodec is CodecType.VP8 or CodecType.VP9;

        return candidate.Container switch
        {
            StreamContainer.Fmp4 => preferWebm ? 1 : 0,
            StreamContainer.Webm => preferWebm ? 0 : 1,
            _ => 2
        };
    }

    private static int TransportRank(StreamTransport transport) => transport switch
    {
        StreamTransport.Ws => 0,
        StreamTransport.Rtsp => 1,
        _ => 2
    };
}
