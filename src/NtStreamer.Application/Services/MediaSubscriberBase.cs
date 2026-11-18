using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application;

public abstract class MediaSubscriberBase : IMediaSubscriber
{
    private readonly Channel<PooledMediaPacket> _queue;
    private readonly HashSet<int> _trackFilter;
    private readonly ConcurrentDictionary<int, bool> _keyFrameSeen;

    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;

    private long _droppedPackets;
    private long _sentPackets;
    private volatile bool _disposed;

    private volatile int _priming = 1;
    private readonly object _primeLock = new();
    private List<PooledMediaPacket>? _primeHold = new();

    protected ILogger Logger { get; }
    protected IMediaChannel Channel { get; }

    public string SubscriberId { get; }
    public string ConnectionId { get; }

    public IReadOnlyCollection<int> SubscribedTrackIndices => _trackFilter;

    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

    public long SentPackets => Interlocked.Read(ref _sentPackets);

    protected MediaSubscriberBase(
        IMediaChannel channel,
        string subscriberId,
        IEnumerable<int> trackIndices,
        int queueCapacity = 512,
        ILogger? logger = null,
        string? connectionId = null)
    {
        Channel = channel ?? throw new ArgumentNullException(nameof(channel));
        SubscriberId = subscriberId ?? throw new ArgumentNullException(nameof(subscriberId));
        ConnectionId = connectionId ?? string.Empty;
        Logger = logger ?? NullLogger.Instance;

        _trackFilter = new HashSet<int>(trackIndices);
        if (_trackFilter.Count == 0)
            throw new ArgumentException("At least one track must be subscribed.", nameof(trackIndices));

        _keyFrameSeen = new ConcurrentDictionary<int, bool>();
        foreach (var idx in _trackFilter)
        {
            var track = channel.GetTrackByIndex(idx);
            _keyFrameSeen[idx] = !(track?.RequiresKeyFrame ?? false);
        }

        _queue = System.Threading.Channels.Channel.CreateBounded<PooledMediaPacket>(
            new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
                AllowSynchronousContinuations = false,
            },
            itemDropped: DroppedByQueue);

        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    private void DroppedByQueue(PooledMediaPacket dropped)
    {
        Interlocked.Increment(ref _droppedPackets);
        try
        {
            dropped.ReleaseReference();
        }
        catch { /* ignore */ }
    }

    public void Deliver(PooledMediaPacket packet)
    {
        if (_disposed)
        {
            packet.ReleaseReference();
            return;
        }

        if (_priming == 1)
        {
            lock (_primeLock)
            {
                if (_priming == 1)
                {
                    _primeHold!.Add(packet);
                    return;
                }
            }
        }

        EnqueueLive(packet);
    }

    private void EnqueueLive(PooledMediaPacket packet)
    {
        if (!_keyFrameSeen.TryGetValue(packet.StreamIndex, out var seen))
        {
            packet.ReleaseReference();
            return;
        }

        if (!seen)
        {
            if (!packet.IsKeyPacket)
            {
                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
                return;
            }
            _keyFrameSeen[packet.StreamIndex] = true;
        }

        if (!_queue.Writer.TryWrite(packet))
        {
            Interlocked.Increment(ref _droppedPackets);
            packet.ReleaseReference();
        }
    }

    public void DeliverSnapshot(PooledMediaPacket[] snapshot)
    {
        snapshot ??= Array.Empty<PooledMediaPacket>();

        if (_disposed)
        {
            foreach (var p in snapshot)
            {
                try
                {
                    p.ReleaseReference();
                }
                catch
                { /* ignore */ }
            }
            FlushHoldOnDispose();
            return;
        }

        long cut = -1;
        for (int i = 0; i < snapshot.Length; i++)
        {
            var packet = snapshot[i];

            if (!_trackFilter.Contains(packet.StreamIndex))
            {
                packet.ReleaseReference();
                continue;
            }

            if (packet.SequenceNumber > cut)
                cut = packet.SequenceNumber;

            _keyFrameSeen[packet.StreamIndex] = true;

            if (!_queue.Writer.TryWrite(packet))
            {
                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
            }
        }

        List<PooledMediaPacket>? hold;
        lock (_primeLock)
        {
            hold = _primeHold;
            _primeHold = null;
            _priming = 0;
        }

        if (hold == null || hold.Count == 0)
            return;

        hold.Sort(static (a, b) => a.SequenceNumber.CompareTo(b.SequenceNumber));

        foreach (var packet in hold)
        {
            if (packet.SequenceNumber <= cut)
            {
                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
                continue;
            }

            EnqueueLive(packet);
        }
    }

    private void FlushHoldOnDispose()
    {
        List<PooledMediaPacket>? hold;
        lock (_primeLock)
        {
            hold = _primeHold;
            _primeHold = null;
            _priming = 0;
        }
        if (hold == null)
            return;
        foreach (var p in hold)
        {
            try
            {
                p.ReleaseReference();
            }
            catch { /* ignore */ }
        }
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var packet in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await SendPacketAsync(packet, ct).ConfigureAwait(false);
                    Interlocked.Increment(ref _sentPackets);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex,
                        "Subscriber '{Id}' failed to send packet on channel '{Path}'. Closing.",
                        SubscriberId, Channel.Path);
                    break;
                }
                finally
                {
                    packet.ReleaseReference();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Subscriber '{Id}' worker crashed", SubscriberId);
        }
        finally
        {
            DrainQueue();
            try
            {
                OnClosed();
            }
            catch { /* ignore */ }
            Channel.Unsubscribe(this);
        }
    }

    private void DrainQueue()
    {
        while (_queue.Reader.TryRead(out var pkt))
        {
            try
            {
                pkt.ReleaseReference();
            }
            catch { /* ignore */ }
        }
    }

    protected abstract ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken);

    protected virtual void OnClosed() { }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        FlushHoldOnDispose();

        _queue.Writer.TryComplete();
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException) { }

        try
        {
            if (!_workerTask.IsCompleted)
                _workerTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch { /* ignore */ }

        try
        {
            _cts.Dispose();
        }
        catch { /* ignore */ }
    }
}
