using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Единый подписчик-муксер для MSE: муксит треки канала выбранным муксером (fMP4 или WebM)
/// и раздаёт готовые байты подключённым <see cref="MseWebSocketClient"/>. Контейнер и набор
/// поддерживаемых кодеков задаёт сам муксер — подписчик codec-agnostic.
/// Один экземпляр на пару (канал, контейнер); ref-count в <see cref="MseMuxerRegistry"/>.
/// </summary>
public sealed class MseMuxerSubscriber : MediaSubscriberBase, ISubscriberGroup
{
    private readonly IMseMuxer _muxer;

    private readonly object _clientsLock = new();
    private readonly List<MseWebSocketClient> _clients = new();
    private byte[]? _cachedInitSegment;

    public event Action? Closed;

    /// <summary>Контейнер этого подписчика ("fmp4" | "webm").</summary>
    public string Container { get; }

    public int ClientCount
    {
        get { lock (_clientsLock) return _clients.Count; }
    }

    public MseMuxerSubscriber(
        IMediaChannel channel,
        IMseMuxerFactory factory,
        ILogger? logger = null)
        : base(channel,
               subscriberId: $"mse-{factory.Container}:{channel.Path}",
               trackIndices: GetDeliverableTrackIndices(channel, factory),
               logger: logger)
    {
        Container = factory.Container;
        _muxer = factory.Create(OnSegmentReady);

        foreach (var index in SubscribedTrackIndices)
        {
            var track = channel.GetTrackByIndex(index);
            if (track == null)
                continue;
            _muxer.InitializeTrack(track);
        }
    }

    private static IEnumerable<int> GetDeliverableTrackIndices(IMediaChannel channel, IMseMuxerFactory factory) =>
        channel.Tracks.Where(factory.CanDeliver).Select(t => t.Index);

    /// <summary>
    /// RFC 6381 codec-строка потока (для mime клиенту). Может быть null, пока муксер
    /// не разобрал конфигурацию треков.
    /// </summary>
    public string? TryGetCodecString() => _muxer.TryGetCodecString();

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        _muxer.ProcessPacket(packet);
        return ValueTask.CompletedTask;
    }

    private void OnSegmentReady(byte[] data)
    {
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            // Первый вышедший блок — init-сегмент (moov / EBML+Tracks): кэшируем для новых клиентов.
            _cachedInitSegment ??= data;
            snapshot = _clients.ToArray();
        }

        foreach (var client in snapshot)
            client.Enqueue(data);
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
            client.Enqueue(initSegment);
    }

    public void RemoveClient(MseWebSocketClient client)
    {
        lock (_clientsLock)
            _clients.Remove(client);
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
            client.CloseDueToChannelClosed();

        _muxer.Dispose();
        Closed?.Invoke();
    }
}
