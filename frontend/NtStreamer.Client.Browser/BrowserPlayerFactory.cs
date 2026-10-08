using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Browser;

/// <summary>
/// Browser player: MSE over WebSocket. Picks the first MSE option the browser can decode, checked
/// through MediaSource.isTypeSupported on the pre-built MIME (from the server's codec hints), so a
/// channel that fMP4 cannot play falls back to WebM before connecting.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlayerFactory(IUiDispatcher dispatcher) : IPlayerFactory
{
    private static readonly IReadOnlySet<StreamTransport> Transports = new HashSet<StreamTransport> { StreamTransport.Ws };

    public IReadOnlySet<StreamTransport> SupportedTransports => Transports;

    public PlayerSource? Select(IEnumerable<PlayerSource> candidates) =>
        candidates.FirstOrDefault(candidate =>
            candidate.Transport == StreamTransport.Ws && IsTypeSupported(candidate.Mime ?? string.Empty));

    public IPlayerSession Create(PlayerSource source)
    {
        var session = new BrowserPlayerSession(dispatcher, source);
        session.Start();
        return session;
    }

    [JSImport("isTypeSupported", "player")]
    private static partial bool IsTypeSupported(string mime);
}
