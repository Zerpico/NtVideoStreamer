using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Browser;

/// <summary>
/// Browser player: MSE over WebSocket. Picks the first MSE option the browser can decode, checked
/// through MediaSource.isTypeSupported on the pre-built MIME (from the server's codec hints), so a
/// channel that fMP4 cannot play falls back to WebM before connecting.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlayerFactory(IUiDispatcher dispatcher, ShellOverlayState shellState) : IPlayerFactory
{
    private static readonly IReadOnlySet<StreamTransport> Transports = new HashSet<StreamTransport> { StreamTransport.Ws };

    public IReadOnlySet<StreamTransport> SupportedTransports => Transports;

    public PlaybackPlan? Select(PlaybackPlan plan)
    {
        PlaybackCandidate[] candidates = plan.Candidates
            .Where(candidate =>
                candidate.Transport == StreamTransport.Ws &&
                candidate.Container is not null &&
                IsTypeSupported(candidate.Mime ?? string.Empty))
            .ToArray();

        return candidates.Length == 0
            ? null
            : new PlaybackPlan(candidates, plan.ChannelHasVideo, plan.ChannelHasAudio, plan.ChannelVideoCodec);
    }

    public IPlayerSession Create(PlaybackPlan plan)
    {
        var session = new BrowserPlayerSession(dispatcher, shellState, plan);
        session.Start();
        return session;
    }

    [JSImport("isTypeSupported", "player")]
    private static partial bool IsTypeSupported(string mime);
}
