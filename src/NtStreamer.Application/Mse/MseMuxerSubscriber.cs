using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Единый подписчик-муксер для MSE: муксит выбранный набор треков канала выбранным муксером
/// (fMP4 или WebM) и раздаёт готовые байты подключённым <see cref="MseWebSocketClient"/>. Контейнер
/// и набор поддерживаемых кодеков задаёт сам муксер — подписчик codec-agnostic.
/// Один экземпляр на (канал, контейнер, набор треков); ref-count в <see cref="MseMuxerRegistry"/>.
/// </summary>
public sealed class MseMuxerSubscriber : MediaSubscriberBase, ISubscriberGroup
{
    private readonly IMseMuxer _muxer;

    private readonly object _clientsLock = new();
    private readonly List<MseWebSocketClient> _clients = new();
    private byte[]? _cachedInitSegment;

    public event Action? Closed;

    /// <summary>Контейнер этого подписчика.</summary>
    public StreamContainer Container { get; }

    /// <summary>
    /// Стабильный ключ набора треков, которые муксит этот экземпляр (например "0,1").
    /// Входит в идентификатор подписчика и в ключ реестра: клиенты с тем же набором
    /// делят один муксер.
    /// </summary>
    public string SelectionKey { get; }

    public int ClientCount
    {
        get { lock (_clientsLock) return _clients.Count; }
    }

    public MseMuxerSubscriber(
        IMediaChannel channel,
        IMseMuxerFactory factory,
        IReadOnlyList<int> trackIndices,
        ILogger? logger = null)
        : base(channel,
               subscriberId: $"mse-{factory.Container}:{channel.Path}:{TrackSelection.FromIndices(trackIndices).Key}",
               trackIndices: trackIndices,
               logger: logger)
    {
        Container = factory.Container
            ?? throw new InvalidOperationException($"MSE factory '{factory.Id}' does not declare a container.");
        SelectionKey = TrackSelection.FromIndices(trackIndices).Key;
        _muxer = factory.Create(OnSegmentReady);

        foreach (var index in SubscribedTrackIndices)
        {
            var track = channel.GetTrackByIndex(index);
            if (track == null)
                continue;
            _muxer.InitializeTrack(track);
        }
    }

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

    //FileStream file = new FileStream("som.webm", FileMode.CreateNew, FileAccess.Write);

    private void OnSegmentReady(byte[] data)
    {
        MseWebSocketClient[] snapshot;
        lock (_clientsLock)
        {
            // Первый вышедший блок — init-сегмент (moov / EBML+Tracks): кэшируем для новых клиентов.
            _cachedInitSegment ??= data;
            snapshot = _clients.ToArray();
        }

        //file.Write(data);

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
        //file.Flush();
        //file.Close();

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
