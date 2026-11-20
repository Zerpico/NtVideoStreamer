using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Playback;

public sealed record PlaybackCandidate(
    PlaybackOptionResponse Option,
    IReadOnlyList<int> TrackIndices,
    string Url,
    string? Mime)
{
    private IReadOnlyList<PlaybackTrackResponse> Tracks => Option.Tracks ?? [];

    private IEnumerable<PlaybackTrackResponse> SelectedTracks =>
        TrackIndices.Count == 0
            ? Tracks
            : Tracks.Where(track => TrackIndices.Contains(track.Index));

    public StreamTransport Transport => Option.Transport;

    public StreamContainer? Container => Option.Container;

    public string SelectionKey => string.Join(",", TrackIndices);

    public bool HasVideo => SelectedTracks.Any(track => track.MediaType == MediaType.Video);

    public bool HasAudio => SelectedTracks.Any(track => track.MediaType == MediaType.Audio);

    public CodecType? VideoCodec =>
        SelectedTracks.FirstOrDefault(track => track.MediaType == MediaType.Video)?.CodecType;

    public bool OptionHasVideo => Tracks.Any(track => track.MediaType == MediaType.Video);

    public bool OptionHasAudio => Tracks.Any(track => track.MediaType == MediaType.Audio);

    public PlayerSource Source => new(Transport, Url, Mime);
}
