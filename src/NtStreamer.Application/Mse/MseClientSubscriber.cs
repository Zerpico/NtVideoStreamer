using System.Net.WebSockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Application.Mse;

public sealed class MseClientSubscriber : IMediaSubscriber, IDisposable
{
    private readonly Fmp4MediaSource _source;
    private readonly IMediaChannel _channel;
    private readonly WebSocket _webSocket;
    private readonly ILogger _logger;
    private readonly ConnectionMetrics? _connectionMetrics;
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<PooledMediaPacket> _packetQueue;
    private readonly Task _workerTask;
    private readonly HashSet<int> _trackIndices;

    private volatile bool _disposed;
    private long _segmentsSent;
    private long _bytesSent;
    private long _packetsDropped;

    public string ClientId { get; }
    public string ConnectionId { get; }
    public string SubscriberId => ClientId;
    public IReadOnlyCollection<int> SubscribedTrackIndices => _trackIndices;
    public long SegmentsSent => Interlocked.Read(ref _segmentsSent);
    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long PacketsDropped => Interlocked.Read(ref _packetsDropped);

    public MseClientSubscriber(
        Fmp4MediaSource source,
        IMediaChannel channel,
        string clientId,
        string connectionId,
        WebSocket webSocket,
        ConnectionMetrics? connectionMetrics,
        HashSet<int> trackIndices,
        ILogger? logger = null,
        int queueCapacity = 512)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        ClientId = clientId ?? throw new ArgumentNullException(nameof(clientId));
        ConnectionId = connectionId;
        _webSocket = webSocket ?? throw new ArgumentNullException(nameof(webSocket));
        _connectionMetrics = connectionMetrics;
        _logger = logger ?? NullLogger.Instance;
        _trackIndices = new HashSet<int>(trackIndices);

        _packetQueue = Channel.CreateBounded<PooledMediaPacket>(
            new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest
            },
            itemDropped: OnPacketDropped);

        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    private void OnPacketDropped(PooledMediaPacket packet)
    {
        Interlocked.Increment(ref _packetsDropped);
        try { packet.ReleaseReference(); }
        catch { }
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var packet in _packetQueue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    _source.ProcessPacket(packet);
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
            _logger.LogError(ex, "MseClientSubscriber worker crashed for client {ClientId}", ClientId);
        }
    }

    public void Deliver(PooledMediaPacket packet)
    {
        if (_disposed)
        {
            packet.ReleaseReference();
            return;
        }

        // MediaChannel.DeliverOne already added a reference for us
        // We just need to enqueue it, worker will release the reference
        if (!_packetQueue.Writer.TryWrite(packet))
        {
            // Queue is full and we couldn't write, release the reference given by MediaChannel
            Interlocked.Increment(ref _packetsDropped);
            packet.ReleaseReference();
        }
    }

    public void DeliverSnapshot(PooledMediaPacket[] snapshot)
    {
        foreach (var packet in snapshot)
        {
            if (!_trackIndices.Contains(packet.StreamIndex))
            {
                packet.ReleaseReference();
                continue;
            }

            // Snapshot packets already have refcount=1 from GopCache.Snapshot()
            // We need to add reference before enqueueing because worker will release it
            packet.AddReference();

            if (!_packetQueue.Writer.TryWrite(packet))
            {
                // Queue is full, release both references (original + the one we added)
                Interlocked.Increment(ref _packetsDropped);
                packet.ReleaseReference();
                packet.ReleaseReference();
            }
        }
    }

    public void OnInitSegment(byte[] data)
    {
        SendAsync(data, "init").ConfigureAwait(false);
    }

    public void OnSegment(Fmp4Segment segment)
    {
        SendAsync(segment.Data, $"segment-{segment.SequenceNumber}").ConfigureAwait(false);
    }

    private async Task SendAsync(byte[] data, string label)
    {
        if (_disposed || _cts.IsCancellationRequested) return;

        try
        {
            if (_webSocket.State != WebSocketState.Open)
            {
                _logger.LogWarning("WebSocket not open for client {ClientId}, state={State}", ClientId, _webSocket.State);
                return;
            }

            await _webSocket.SendAsync(
                data,
                WebSocketMessageType.Binary,
                WebSocketMessageFlags.EndOfMessage,
                _cts.Token);

            Interlocked.Increment(ref _segmentsSent);
            Interlocked.Add(ref _bytesSent, data.Length);

            _connectionMetrics?.RecordMediaSend(data.Length);

            _logger.LogDebug("Sent {Label} to client {ClientId}: {Size} bytes", label, ClientId, data.Length);
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException ex)
        {
            _logger.LogWarning(ex, "WebSocket error sending to client {ClientId}", ClientId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send to client {ClientId}", ClientId);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Complete the channel and wait for worker to finish
        _packetQueue.Writer.TryComplete();
        try { _cts.Cancel(); } catch { }

        try
        {
            if (!_workerTask.IsCompleted)
                _workerTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch { }

        try { _cts.Dispose(); } catch { }

        // Drain remaining packets from queue
        while (_packetQueue.Reader.TryRead(out var packet))
        {
            try { packet.ReleaseReference(); }
            catch { }
        }
    }
}
