using System.Net.WebSockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Buffers;

namespace NtStreamer.Delivery.Mse;

/// <summary>
/// Один экземпляр на WebSocket-соединение браузера. Держит ограниченную по байтам очередь
/// с единственным потоком-писателем, чтобы MseMuxerSubscriber отдавал готовые
/// init-сегменты/фрагменты, не блокируясь на медленном клиенте.
/// </summary>
public sealed class MseWebSocketClient : ISubscriberIdentity
{
    public const long DefaultMaxQueueBytes = 16L * 1024 * 1024;

    private readonly WebSocket _socket;
    private readonly ConnectionMetricsReporter? _connection;
    private readonly ILogger _logger;
    private readonly Channel<MediaBufferLease> _queue;
    private readonly object _queueGate = new();
    private readonly long _maxQueueBytes;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writerTask;

    private long _queuedBytes;
    private long _droppedPackets;
    private int _stopped;

    public string RemoteEndPoint { get; }
    public string SubscriberId { get; }
    public string ConnectionId => _connection?.ConnectionId ?? string.Empty;
    public CancellationToken StopToken => _cts.Token;
    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);
    public long QueuedBytes => Interlocked.Read(ref _queuedBytes);

    public MseWebSocketClient(
        WebSocket socket,
        string remoteEndPoint,
        ConnectionMetricsReporter? connection = null,
        long maxQueueBytes = DefaultMaxQueueBytes,
        ILogger? logger = null,
        string? variantLabel = null)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        if (maxQueueBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxQueueBytes));
        _maxQueueBytes = maxQueueBytes;
        RemoteEndPoint = remoteEndPoint;
        _connection = connection;
        _logger = logger ?? NullLogger.Instance;
        // variantLabel = "mse-{container}:{trackSet}" - различает варианты одного канала в метриках.
        SubscriberId = string.IsNullOrEmpty(variantLabel)
            ? $"mse:{remoteEndPoint}"
            : $"{variantLabel}:{remoteEndPoint}";

        _queue = Channel.CreateUnbounded<MediaBufferLease>(new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });

        _writerTask = Task.Run(() => WriterLoopAsync(_cts.Token));
    }

    /// <summary>
    /// Кладёт готовый init-сегмент или фрагмент; не блокирует. Владение ссылкой lease
    /// переходит клиенту: при отказе/отправке/остановке она будет освобождена.
    /// </summary>
    public void Enqueue(MediaBufferLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);

        int length;
        try
        {
            length = lease.Data.Length;
        }
        catch
        {
            lease.Release();
            throw;
        }

        var accepted = false;
        var overflow = false;
        lock (_queueGate)
        {
            if (Volatile.Read(ref _stopped) == 0)
            {
                if (length <= _maxQueueBytes - _queuedBytes &&
                    _queue.Writer.TryWrite(lease))
                {
                    _queuedBytes += length;
                    accepted = true;
                }
                else
                {
                    overflow = true;
                }
            }
        }

        if (accepted)
            return;

        lease.Release();
        if (overflow && Volatile.Read(ref _stopped) == 0)
        {
            Interlocked.Increment(ref _droppedPackets);
            Stop();
        }
    }

    private async Task WriterLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var lease in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    var data = lease.Data;
                    lock (_queueGate)
                        _queuedBytes = Math.Max(0, _queuedBytes - data.Length);

                    await _socket.SendAsync(data, WebSocketMessageType.Binary, endOfMessage: true, ct).ConfigureAwait(false);
                    _connection?.Sent(data.Length);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "MSE client '{RemoteEndPoint}' send failed, closing.", RemoteEndPoint);
                    break;
                }
                finally
                {
                    lease.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ok
        }
        finally
        {
            Stop();
            DrainQueued();
        }
    }

    /// <summary>Вызывается MseMuxerSubscriber, когда сам канал/муксер закрылся.</summary>
    public void CloseDueToChannelClosed() => Stop();

    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
            return;

        _queue.Writer.TryComplete();
        try
        {
             _cts.Cancel();
        }
        catch (ObjectDisposedException) { }

        DrainQueued();
    }

    private void DrainQueued()
    {
        while (_queue.Reader.TryRead(out var lease))
            lease.Release();
        lock (_queueGate)
            _queuedBytes = 0;
    }

    /// <summary> Останавливает клиента и ждёт завершения writer'а, чтобы не закрывать сокет под активным SendAsync </summary>
    public async Task StopAsync(TimeSpan timeout)
    {
        Stop();

        try
        {
            await _writerTask.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _logger.LogDebug("MSE client '{RemoteEndPoint}' writer did not stop in {Timeout}", RemoteEndPoint, timeout);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_writerTask.IsCompleted)
            {
                try
                {
                    _cts.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }
}
