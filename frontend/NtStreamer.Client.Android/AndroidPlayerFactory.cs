using System.Collections.Generic;
using System.Linq;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Services;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Android;

/// <summary>
/// Android player: Media3 ExoPlayer fed by the fMP4 WebSocket stream.
/// </summary>
internal sealed class AndroidPlayerFactory(IUiDispatcher dispatcher, ShellOverlayState shellState) : IPlayerFactory
{
    private static readonly IReadOnlySet<StreamTransport> Transports = new HashSet<StreamTransport> { StreamTransport.Ws };

    public IReadOnlySet<StreamTransport> SupportedTransports => Transports;

    public PlaybackPlan? Select(PlaybackPlan plan)
    {
        PlaybackCandidate[] candidates = plan.Candidates
            .Where(candidate =>
                candidate.Transport == StreamTransport.Ws &&
                candidate.Container == StreamContainer.Fmp4)
            .ToArray();

        return candidates.Length == 0
            ? null
            : new PlaybackPlan(candidates, plan.ChannelHasVideo, plan.ChannelHasAudio, plan.ChannelVideoCodec);
    }

    public IPlayerSession Create(PlaybackPlan plan) =>
        new AndroidPlayerSession(dispatcher, plan.Candidates[0].Source, shellState);
}
