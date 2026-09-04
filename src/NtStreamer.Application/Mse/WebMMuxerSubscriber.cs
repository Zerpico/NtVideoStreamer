using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

/// <summary>
/// WebM-аналог <see cref="Fmp4MuxerSubscriber"/>: муксит подписанные треки в WebM-поток
/// (init-сегмент + Cluster'ы) и раздаёт байты подключённым <see cref="MseWebSocketClient"/>
/// (тот же codec-agnostic транспорт). Один экземпляр на канал (ref-count в реестре).
/// </summary>
public sealed class WebMMuxerSubscriber : MediaSubscriberBase, ISubscriberGroup
{
    private readonly IWebMMuxerEngine _engine;

    private readonly object _clientsLock = new();
    private readonly List<MseWebSocketClient> _clients = new();
    private byte[]? _cachedInitSegment;

    public event Action? Closed;

    public int ClientCount
    {
        get { lock (_clientsLock) return _clients.Count; }
    }

    public WebMMuxerSubscriber(
        IMediaChannel channel,
        IWebMMuxerEngineFactory engineFactory,
        ILogger? logger = null)
        : base(channel, subscriberId: $"webm-muxer:{channel.Path}", trackIndices: GetSupportedTrackIndices(channel), logger: logger)
    {
        _engine = engineFactory.Create(OnSegmentReady);
        foreach (var index in SubscribedTrackIndices)
        {
            var track = channel.GetTrackByIndex(index);
            if (track == null)
                continue;
            _engine.InitializeTrack(track);
        }
    }

    private static IEnumerable<int> GetSupportedTrackIndices(IMediaChannel channel) =>
        channel.Tracks.Where(WebmCodecSupport.IsCodecPlayable).Select(t => t.Index);

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        _engine.ProcessPacket(packet);
        return ValueTask.CompletedTask;
    }

    private void OnSegmentReady(byte[] data)
    {
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            // Первый вышедший блок — это init-сегмент (EBML Header + Segment + Info + Tracks).
            _cachedInitSegment ??= data;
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
