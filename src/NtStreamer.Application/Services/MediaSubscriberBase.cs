using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application;

public abstract class MediaSubscriberBase : IMediaSubscriber
{
    private readonly object _lifecycleLock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<int> _trackFilter;
    private Task? _workerTask;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;
    private long _sentPackets;
    private long _droppedPackets;

    protected ILogger Logger { get; }
    protected IMediaChannel Channel { get; }
    public string SubscriberId { get; }
    public string ConnectionId { get; }
    public IReadOnlyCollection<int> SubscribedTrackIndices => _trackFilter;
    public virtual MediaSubscriberStartupMode StartupMode => MediaSubscriberStartupMode.LatestKeyFrame;

    /// <summary>Пакеты, потерянные этим подписчиком из-за отставания от истории канала.</summary>
    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

    public long SentPackets => Interlocked.Read(ref _sentPackets);

    protected MediaSubscriberBase(IMediaChannel channel, string subscriberId,
        IEnumerable<int> trackIndices,
        ILogger? logger = null, string? connectionId = null)
    {
        Channel = channel ?? throw new ArgumentNullException(nameof(channel));
        SubscriberId = subscriberId ?? throw new ArgumentNullException(nameof(subscriberId));
        ConnectionId = connectionId ?? string.Empty;
        Logger = logger ?? NullLogger.Instance;
        _trackFilter = new HashSet<int>(trackIndices);
        if (_trackFilter.Count == 0)
            throw new ArgumentException("At least one track must be subscribed.", nameof(trackIndices));
    }

    public void StartReading(IMediaPacketReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_workerTask is not null)
                throw new InvalidOperationException("Subscriber already has a packet reader.");

            var token = _cts.Token;
            _workerTask = Task.Run(() => WorkerLoopAsync(reader, token));
        }
    }

    private async Task WorkerLoopAsync(IMediaPacketReader reader, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var result = reader.TryRead(out var packet);
                if (result == MediaPacketReadResult.Empty)
                {
                    await reader.WaitForDataAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (result == MediaPacketReadResult.Closed)
                    return;

                if (result == MediaPacketReadResult.Overrun)
                {
                    Logger.LogWarning("Subscriber '{Id}' fell behind retained history on '{Path}'. Closing.",
                        SubscriberId, Channel.Path);
                    return;
                }

                try
                {
                    await SendPacketAsync(packet!, cancellationToken).ConfigureAwait(false);
                    Interlocked.Increment(ref _sentPackets);
                }
                finally
                {
                    packet!.ReleaseReference();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Subscriber '{Id}' failed on channel '{Path}'. Closing.", SubscriberId, Channel.Path);
        }
        finally
        {
            try
            {
                // Значение читается до Dispose: после закрытия оно должно остаться в снимке метрик.
                Interlocked.Exchange(ref _droppedPackets, reader.DroppedPackets);
                reader.Dispose();
            }
            finally
            {
                Close();
            }
        }
    }

    private void Close()
    {
        try
        {
            OnClosed();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Subscriber '{Id}' close callback failed.", SubscriberId);
        }
        finally
        {
            try
            {
                Channel.Unsubscribe(this);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Subscriber '{Id}' unsubscribe failed.", SubscriberId);
            }
            finally
            {
                _closed.TrySetResult();
            }
        }
    }

    protected abstract ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken);
    protected virtual void OnClosed() { }

    public void Dispose()
    {
        Task? worker;
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            worker = _workerTask;
        }

        _cts.Cancel();

        // Never synchronously join a worker: OnClosed may dispose this subscriber.
        if (worker is null)
        {
            try
            {
                Close();
            }
            finally
            {
                _cts.Dispose();
            }
        }
        else
        {
            _ = worker.ContinueWith(_ => _cts.Dispose(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <summary>Completes after processing has stopped and close callbacks have run.</summary>
    public Task Completion => _closed.Task;
}
