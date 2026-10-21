using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Playback;

public sealed record PlaybackPlan(
    IReadOnlyList<PlaybackCandidate> Candidates,
    bool ChannelHasVideo = false,
    bool ChannelHasAudio = false,
    CodecType? ChannelVideoCodec = null)
{
    public bool IsEmpty => Candidates.Count == 0;

    public PlaybackCandidate? First => Candidates.Count > 0 ? Candidates[0] : null;
}
