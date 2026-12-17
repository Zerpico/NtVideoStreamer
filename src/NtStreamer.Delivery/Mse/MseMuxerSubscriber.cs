using Microsoft.Extensions.Logging;
using NtStreamer.Application;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Buffers;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Delivery.Common.Buffers;

namespace NtStreamer.Delivery.Mse;

/// <summary>
/// Единый подписчик-муксер для MSE: муксит выбранный набор треков канала выбранным муксером
/// (fMP4 или WebM) и раздаёт готовые сегменты подключённым MseWebSocketClient. Контейнер и набор
/// кодеков задаёт сам муксер - подписчик codec-agnostic. Один экземпляр на (канал, контейнер,
/// набор треков); ref-count в MseMuxerRegistry.
/// </summary>
public sealed class MseMuxerSubscriber : MediaSubscriberBase, ISubscriberGroup
{
    private readonly IMseMuxer _muxer;
    private readonly SegmentMemoryBudget? _budget;
    private readonly object _muxerLock = new();

    private readonly object _clientsLock = new();
    private readonly List<MseWebSocketClient> _clients = new();
    private MediaBufferLease? _cachedInitSegment;
    private bool _initSegmentSeen;
    private bool _budgetRejected;
    private bool _closed;
    private long _processErrors;
    private readonly TaskCompletionSource<string?> _codecStringReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public event Action? Closed;

    /// <summary> Контейнер этого подписчика </summary>
    public StreamContainer Container { get; }

    // Стабильный ключ набора треков, которые муксит экземпляр (например "0,1"). Входит в id
    // подписчика и ключ реестра: клиенты с тем же набором делят один муксер.
    public string SelectionKey { get; }

    public int ClientCount
    {
        get { lock (_clientsLock) return _clients.Count; }
    }

    public MseMuxerSubscriber(
        IMediaChannel channel,
        IMseMuxerFactory factory,
        IReadOnlyList<int> trackIndices,
        ILogger? logger = null,
        SegmentMemoryBudget? budget = null)
        : base(channel,
               subscriberId: $"mse-{factory.Container}:{channel.Path}:{TrackSelection.FromIndices(trackIndices).Key}",
               trackIndices: trackIndices,
               logger: logger)
    {
        Container = factory.Container
            ?? throw new InvalidOperationException($"MSE factory '{factory.Id}' does not declare a container.");
        SelectionKey = TrackSelection.FromIndices(trackIndices).Key;
        _budget = budget;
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
    /// RFC 6381 codec-строка потока (для mime клиенту); null, пока муксер не разобрал треки.
    /// </summary>
    public string? TryGetCodecString()
    {
        lock (_muxerLock)
        {
            var codecs = _muxer.TryGetCodecString();
            if (codecs is not null)
                _codecStringReady.TrySetResult(codecs);

            return codecs;
        }
    }

    /// <summary>
    /// Ждёт появления codec-строки (SPS может прийти позже подписки), не опрашивая
    /// муксер по таймеру. Таймаут - потому что MIME можно отдать и без codecs.
    /// </summary>
    public async Task<string?> WaitForCodecStringAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var codecs = TryGetCodecString();
        if (codecs is not null)
            return codecs;

        try
        {
            return await _codecStringReady.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Logger.LogWarning("MSE codec wait timed out on '{Path}' selection={Selection}: sentPackets={Sent}, droppedPackets={Dropped}, tracks={TrackState}",
                Channel.Path, SelectionKey, SentPackets, DroppedPackets,
                string.Join("; ", SubscribedTrackIndices.Select(index => Channel.GetTrackByIndex(index))
                    .Where(track => track is not null)
                    .Select(track => $"{track!.Index}:{track.CodecType}:config={track.IsConfigReady}:parameterSets={track.ParameterSets.Count}")));
            return TryGetCodecString();
        }
    }

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        try
        {
            lock (_muxerLock)
            {
                _muxer.ProcessPacket(packet);
                // Первый SPS может появиться только здесь.
                TryGetCodecString();
            }
        }
        catch (NtStreamer.Core.MediaTimelineException)
        {
            // Продолжение после потери стартового сэмпла не восстанавливает временную шкалу.
            throw;
        }
        catch (ObjectDisposedException)
        {
            // Муксер освободили (канал выключили) - пусть воркер штатно завершится.
            throw;
        }
        catch (Exception ex)
        {
            // Один битый пакет не должен закрывать подписку всем зрителям канала
            long errors = Interlocked.Increment(ref _processErrors);
            if (errors <= 3 || errors % 100 == 0)
            {
                Logger.LogWarning(ex,
                    "Muxer '{Container}' failed to process packet on '{Path}' (error #{Count}); packet dropped",
                    Container, Channel.Path, errors);
            }
        }

        return ValueTask.CompletedTask;
    }

    private void OnSegmentReady(MediaBufferLease lease)
    {
        var close = false;
        lock (_clientsLock)
        {
            if (_closed || _budgetRejected)
            {
                lease.Release();
                return;
            }

            var length = lease.Data.Length;
            if (_budget is not null && !_budget.TryReserve(length))
            {
                _budgetRejected = true;
                Logger.LogWarning(
                    "MSE stream closed: memory budget exhausted on '{Path}' selection={Selection} bytes={Bytes}",
                    Channel.Path, SelectionKey, length);
                lease.Release();
                close = true;
            }
            else
            {
                // Первый вышедший блок - init-сегмент (moov / EBML+Tracks): кэшируем для новых клиентов.
                var isInit = !_initSegmentSeen;
                _initSegmentSeen = true;
                var tracked = _budget is null
                    ? lease
                    : MediaBufferLease.Create(lease.Data, lease, () => _budget.Release(length));

                if (isInit)
                {
                    _cachedInitSegment?.Release();
                    _cachedInitSegment = tracked;
                }

                foreach (var client in _clients)
                {
                    if (tracked.TryAddRef())
                        client.Enqueue(tracked);
                }

                if (!isInit)
                    tracked.Release();
            }
        }

        if (close)
            Dispose();
    }

    /// <summary>Подключает клиента. false - муксер уже закрыт, клиент никуда не добавлен.</summary>
    public bool AddClient(MseWebSocketClient client)
    {
        // Init-сегмент кладём в очередь под тем же локом, что и регистрацию клиента
        lock (_clientsLock)
        {
            if (_closed)
                return false;

            _clients.Add(client);
            if (_cachedInitSegment is { } initSegment && initSegment.TryAddRef())
                client.Enqueue(initSegment);

            return true;
        }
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
        MediaBufferLease? cachedInit;
        lock (_clientsLock)
        {
            _closed = true;
            snapshot = _clients.ToArray();
            _clients.Clear();
            cachedInit = _cachedInitSegment;
            _cachedInitSegment = null;
        }

        foreach (var client in snapshot)
            client.CloseDueToChannelClosed();
        cachedInit?.Release();

        // Незавершённое ожидание codec-строки не должно висеть до таймаута.
        _codecStringReady.TrySetResult(null);

        lock (_muxerLock)
        {
            _muxer.Dispose();
        }
        Closed?.Invoke();
    }
}
