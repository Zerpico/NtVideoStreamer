using System.Collections.Generic;
using System.Linq;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed class DesktopPlayerFactory(IUiDispatcher dispatcher) : IPlayerFactory
{
    private static readonly IReadOnlySet<StreamTransport> Transports =
        new HashSet<StreamTransport> { StreamTransport.Ws };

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
            : new PlaybackPlan(
                candidates,
                plan.ChannelHasVideo,
                plan.ChannelHasAudio,
                plan.ChannelVideoCodec);
    }

    public IPlayerSession Create(PlaybackPlan plan) =>
        new DesktopPlayerSession(dispatcher, plan, plan.Candidates[0].Source);
}
