using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

public sealed class Fmp4MuxerSubscriber : MediaSubscriberBase, ISubscriberGroup
{
    private readonly IFmp4MuxerEngine _engine;

    private readonly object _clientsLock = new();
    private readonly List<MseWebSocketClient> _clients = new();
    private byte[]? _cachedInitSegment;

    public event Action? Closed;

    public int ClientCount
    {
        get { lock (_clientsLock) return _clients.Count; }
    }

    public Fmp4MuxerSubscriber(
        IMediaChannel channel,
        IFmp4MuxerEngineFactory engineFactory,
        ILogger? logger = null)
        : base(channel, subscriberId: $"mse-muxer:{channel.Path}", trackIndices: GetSupportedTrackIndices(channel), logger: logger)
    {
        _engine = engineFactory.Create(OnFragmentReady);
        foreach (var index in SubscribedTrackIndices)
        {
            var track = channel.GetTrackByIndex(index);
            if (track == null)
                continue;
            _engine.InitializeTrack(track);
        }
    }

    private static IEnumerable<int> GetSupportedTrackIndices(IMediaChannel channel) =>
        channel.Tracks.Where(IsSupportedCodec).Select(t => t.Index);

    // Только кодеки, реально воспроизводимые в браузере через fMP4 + MSE.
    // MJPEG/MPEG2/MPEG4/VP8/VVC исключены намеренно: ни один браузер не декодирует их
    // через MSE в контейнере ISO-BMFF (VP8 — только WebM). VP9 работает в Chrome.
    private static bool IsSupportedCodec(MediaTrack track) =>
        track.CodecType is CodecType.H264 or CodecType.HEVC or CodecType.VP9
        or CodecType.AAC or CodecType.OPUS;

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        _engine.ProcessPacket(packet);
        return ValueTask.CompletedTask;
    }

    private void OnFragmentReady(byte[] data)
    {
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            if (_cachedInitSegment == null)
            {
                _cachedInitSegment = data;
            }
            snapshot = _clients.ToArray();
        }

        foreach (var client in snapshot)
        {
            client.Enqueue(data);
        }
    }

    public void AddClient(MseWebSocketClient client)
    {
        byte[]? initSegment;
        lock (_clientsLock)
        {
            _clients.Add(client);
            initSegment = _cachedInitSegment;
        }

        if (initSegment != null)
        {
            client.Enqueue(initSegment);
        }
    }

    public void RemoveClient(MseWebSocketClient client)
    {
        lock (_clientsLock)
        {
            _clients.Remove(client);
        }
    }

    public MseWebSocketClient[] GetClients()
    {
        lock (_clientsLock)
            return _clients.ToArray();
    }

    public IEnumerable<ISubscriberIdentity> GetMembers() => GetClients();

    protected override void OnClosed()
    {
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            snapshot = _clients.ToArray();
            _clients.Clear();
        }

        foreach (var client in snapshot)
        {
            client.CloseDueToChannelClosed();
        }

        _engine.Dispose();

        Closed?.Invoke();
    }
}
