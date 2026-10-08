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
/// Android player: Media3 ExoPlayer over RTSP. Picks the RTSP option (native decoders handle video
/// and audio, so the server needs to do no MSE muxing for this platform).
/// </summary>
internal sealed class AndroidPlayerFactory(IUiDispatcher dispatcher, ShellOverlayState shellState) : IPlayerFactory
{
    private static readonly IReadOnlySet<StreamTransport> Transports = new HashSet<StreamTransport> { StreamTransport.Rtsp };

    public IReadOnlySet<StreamTransport> SupportedTransports => Transports;

    public PlayerSource? Select(IEnumerable<PlayerSource> candidates) =>
        candidates.FirstOrDefault(candidate => candidate.Transport == StreamTransport.Rtsp);

    public IPlayerSession Create(PlayerSource source) => new AndroidPlayerSession(dispatcher, source, shellState);
}
