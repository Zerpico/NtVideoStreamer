using System.Net.WebSockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Application.Mse;

/// <summary>
/// Один экземпляр на WebSocket-соединение браузера. Держит bounded-очередь с единственным
/// потоком-писателем, чтобы MseMuxerSubscriber отдавал готовые init-сегменты/фрагменты,
/// не блокируясь на медленном клиенте.
/// </summary>
public sealed class MseWebSocketClient : ISubscriberIdentity
{
    private readonly WebSocket _socket;
    private readonly ConnectionMetricsReporter? _connection;
    private readonly ILogger _logger;
    private readonly Channel<byte[]> _queue;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writerTask;

    private long _droppedPackets;
    private int _stopped;

    public string RemoteEndPoint { get; }
    public string SubscriberId { get; }
    public string ConnectionId => _connection?.ConnectionId ?? string.Empty;
    public CancellationToken StopToken => _cts.Token;
    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

    public MseWebSocketClient(
        WebSocket socket,
        string remoteEndPoint,
        ConnectionMetricsReporter? connection = null,
        int queueCapacity = 64,
        ILogger? logger = null,
        string? variantLabel = null)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        RemoteEndPoint = remoteEndPoint;
        _connection = connection;
        _logger = logger ?? NullLogger.Instance;
        // variantLabel = "mse-{container}:{trackSet}" - различает варианты одного канала в метриках.
        SubscriberId = string.IsNullOrEmpty(variantLabel)
            ? $"mse:{remoteEndPoint}"
            : $"{variantLabel}:{remoteEndPoint}";

        _queue = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false,
            });

        _writerTask = Task.Run(() => WriterLoopAsync(_cts.Token));
    }

    /// <summary>Кладёт готовый init-сегмент или фрагмент; не блокирует.</summary>
    public void Enqueue(byte[] data)
    {
        if (Volatile.Read(ref _stopped) != 0)
            return;

        if (!_queue.Writer.TryWrite(data) && Volatile.Read(ref _stopped) == 0)
        {
            Interlocked.Increment(ref _droppedPackets);
            Stop();
        }
    }

    private async Task WriterLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var data in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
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
            }
        }
        catch (OperationCanceledException)
        {
            // ok
        }
        finally
        {
            Stop();
            while (_queue.Reader.TryRead(out _))
            {
            }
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
        { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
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
