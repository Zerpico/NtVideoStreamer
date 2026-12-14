using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using NetCoreServer;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Rtmp.Protocol;
using NtStreamer.Rtmp.Transport;

namespace NtStreamer.Rtmp.Session;

internal sealed class RtmpSession : TcpSession, IRtmpSessionHost
{
    private readonly IChannelRegistry _channelRegistry;
    private readonly IMetricsSink _metricsSink;
    private readonly ILogger _logger;
    private readonly RtmpHandshake _handshake = new();
    private readonly RtmpChunkReader _reader = new();
    private readonly RtmpChunkWriter _writer = new();
    private readonly RtmpCommandProcessor _processor;
    private readonly Action<RtmpMessage> _onMessage;
    private readonly Action<string> _onChannelRemoved;
    private readonly object _stateLock = new();
    private readonly object _sendLock = new();

    private ConnectionMetricsReporter? _connection;
    private RtmpSubscriber? _subscriber;
    private IMediaChannel? _channel;
    private long _receivedBytes;
    private long _acknowledgedBytes;

    public RtmpSession(TcpServer server, IChannelRegistry channelRegistry, IMetricsSink metricsSink,
        ILogger logger) : base(server)
    {
        _channelRegistry = channelRegistry;
        _metricsSink = metricsSink;
        _logger = logger;
        _processor = new RtmpCommandProcessor(channelRegistry, this, logger);
        _onMessage = _processor.Process;
        _onChannelRemoved = OnChannelRemoved;
    }

    public string SessionId { get; private set; } = string.Empty;
    public string ConnectionId => _connection?.ConnectionId ?? string.Empty;
    public bool ReceiveAudio { get; set; } = true;
    public bool ReceiveVideo { get; set; } = true;
    public uint WindowAckSize { get; set; }

    protected override void OnConnected()
    {
        SessionId = Id.ToString("N")[..16];
        var remote = Socket?.RemoteEndPoint?.ToString() ?? "unknown";
        _connection = new ConnectionMetricsReporter(_metricsSink, Guid.NewGuid().ToString());
        _connection.Opened(StreamTransport.Rtmp, remote);
        _channelRegistry.ChannelRemoved += _onChannelRemoved;
        _logger.LogInformation("RTMP client {Id} from {Remote} connected", Id, remote);
    }

    protected override void OnDisconnected()
    {
        _channelRegistry.ChannelRemoved -= _onChannelRemoved;
        Unsubscribe();

        if (_connection is not null)
        {
            _connection.Closed();
            _connection = null;
        }

        _logger.LogInformation("RTMP client {Id} disconnected", Id);
    }

    protected override void OnReceived(byte[] buffer, long offset, long size)
    {
        _connection?.Received((int)size);

        try
        {
            var data = buffer.AsSpan((int)offset, (int)size);

            if (!_handshake.IsComplete)
            {
                var result = _handshake.Feed(data);
                if (result.Response is { } response && !SendRaw(response))
                {
                    Disconnect();
                    return;
                }

                if (result.Remainder.Length == 0)
                    return;

                _reader.Feed(result.Remainder.Span, _onMessage);
            }
            else
            {
                _reader.Feed(data, _onMessage);
            }

            MaybeAcknowledge(size);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RTMP session {Id} failed to process input", Id);
            Disconnect();
        }
    }

    protected override void OnError(SocketError error)
    {
        _logger.LogWarning("RTMP TCP session {Id} caught an error: {Error}", Id, error);
    }

    void IRtmpSessionHost.Disconnect() => Disconnect();

    public bool SendMessage(byte messageType, uint chunkStreamId, uint streamId, uint timestamp,
        ReadOnlySpan<byte> payload)
    {
        if (messageType == RtmpMessageType.Video && !ReceiveVideo)
            return true;
        if (messageType == RtmpMessageType.Audio && !ReceiveAudio)
            return true;

        lock (_sendLock)
        {
            if (!IsConnected || IsSocketDisposed)
                return false;

            Span<byte> header = stackalloc byte[RtmpChunkWriter.MaxFirstHeaderSize];
            var headerLength = _writer.WriteFirstHeader(header, chunkStreamId, timestamp, messageType,
                streamId, payload.Length);
            if (!SendAsync(header[..headerLength]))
                return false;

            var sent = headerLength;
            var chunkSize = (int)_writer.ChunkSize;
            var offset = 0;
            while (offset < payload.Length)
            {
                if (offset > 0)
                {
                    var continuation = _writer.WriteContinuationHeader(header, chunkStreamId, timestamp);
                    if (!SendAsync(header[..continuation]))
                        return false;
                    sent += continuation;
                }

                var size = Math.Min(chunkSize, payload.Length - offset);
                if (!SendAsync(payload.Slice(offset, size)))
                    return false;
                sent += size;
                offset += size;
            }

            _connection?.Sent(sent);
            return true;
        }
    }

    private bool SendRaw(ReadOnlySpan<byte> payload)
    {
        lock (_sendLock)
            return SendAsync(payload);
    }

    public bool Subscribe(IMediaChannel channel, IReadOnlyList<MediaTrack> tracks)
    {
        lock (_stateLock)
        {
            if (_subscriber is not null)
                return false;
        }

        var indices = tracks.Select(track => track.Index).ToArray();
        var subscriber = new RtmpSubscriber(channel, $"rtmp:{SessionId}", indices, SendSubscriberMessage,
            ConnectionId, _logger);

        try
        {
            channel.Subscribe(subscriber);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RTMP session {Id}: subscribe to '{Path}' failed", Id, channel.Path);
            subscriber.Dispose();
            return false;
        }

        lock (_stateLock)
        {
            _subscriber = subscriber;
            _channel = channel;
        }

        // Канал могли удалить, пока шла подписка: обработчик события уже не увидит _channel.
        if (_channelRegistry.TryGetChannel(channel.Path) is null)
        {
            Unsubscribe();
            return false;
        }

        return true;
    }

    public void Unsubscribe()
    {
        RtmpSubscriber? subscriber;
        IMediaChannel? channel;
        lock (_stateLock)
        {
            subscriber = _subscriber;
            channel = _channel;
            _subscriber = null;
            _channel = null;
        }

        if (subscriber is null || channel is null)
            return;

        try
        {
            channel.Unsubscribe(subscriber);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RTMP session {Id}: unsubscribe failed", Id);
        }

        try
        {
            subscriber.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RTMP session {Id}: subscriber dispose failed", Id);
        }
    }

    private bool SendSubscriberMessage(byte messageType, uint chunkStreamId, uint timestamp,
        ReadOnlySpan<byte> payload) =>
        SendMessage(messageType, chunkStreamId, _processor.StreamId, timestamp, payload);

    private void MaybeAcknowledge(long size)
    {
        _receivedBytes += size;
        if (WindowAckSize == 0)
            return;

        if (_receivedBytes - _acknowledgedBytes < WindowAckSize)
            return;

        Span<byte> payload = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(payload, (uint)_receivedBytes);
        _acknowledgedBytes = _receivedBytes;
        SendMessage(RtmpMessageType.Acknowledgement, 2, 0, 0, payload);
    }

    private void OnChannelRemoved(string path)
    {
        IMediaChannel? channel;
        lock (_stateLock)
            channel = _channel;

        if (channel is null || !channel.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            return;

        _logger.LogInformation("Channel '{Path}' removed, disconnecting RTMP client {Id}", path, Id);
        Unsubscribe();
        _processor.NotifyPlaybackStopped();
        Disconnect();
    }
}
