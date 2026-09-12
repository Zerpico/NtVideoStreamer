using System.Net.WebSockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Application.Mse;

/// <summary>
/// One instance per browser WebSocket connection. Owns a bounded, single-writer-task
/// send queue so <see cref="MseMuxerSubscriber"/> can hand it already-serialized
/// init-segment/fragment bytes without ever blocking on a slow client's socket.
/// </summary>
public sealed class MseWebSocketClient : ISubscriberIdentity
{
    private readonly WebSocket _socket;
    private readonly ConnectionMetrics? _connectionMetrics;
    private readonly ILogger _logger;
    private readonly Channel<byte[]> _queue;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writerTask;

    private long _droppedPackets;
    private volatile bool _stopped;

    public string RemoteEndPoint { get; }
    public string SubscriberId { get; }
    public string ConnectionId => _connectionMetrics?.ConnectionId ?? string.Empty;
    public CancellationToken StopToken => _cts.Token;
    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

    public MseWebSocketClient(
        WebSocket socket,
        string remoteEndPoint,
        ConnectionMetrics? connectionMetrics = null,
        int queueCapacity = 64,
        ILogger? logger = null,
        string? variantLabel = null)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        RemoteEndPoint = remoteEndPoint;
        _connectionMetrics = connectionMetrics;
        _logger = logger ?? NullLogger.Instance;
        // variantLabel = "mse-{container}:{trackSet}" — различает варианты одного канала в метриках.
        SubscriberId = string.IsNullOrEmpty(variantLabel)
            ? $"mse:{remoteEndPoint}"
            : $"{variantLabel}:{remoteEndPoint}";

        _queue = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
                AllowSynchronousContinuations = false,
            },
            itemDropped: _ => Interlocked.Increment(ref _droppedPackets));

        _writerTask = Task.Run(() => WriterLoopAsync(_cts.Token));
    }

    /// <summary>Queue a ready-made init segment or fragment for delivery. Non-blocking.</summary>
    public void Enqueue(byte[] data)
    {
        if (_stopped)
            return;

        _queue.Writer.TryWrite(data);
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
                    _connectionMetrics?.RecordSend(data.Length);
                    _connectionMetrics?.RecordMediaSend(data.Length);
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
        }
    }

    /// <summary>Called by <see cref="MseMuxerSubscriber"/> when the channel/muxer itself closed.</summary>
    public void CloseDueToChannelClosed() => Stop();

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;

        _queue.Writer.TryComplete();
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}
