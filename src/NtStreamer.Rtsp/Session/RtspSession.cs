using Microsoft.Extensions.Logging;
using NetCoreServer;
using NtStreamer.Infrastructure.Utilities;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Rtp;
using NtStreamer.Rtsp.Messages;
using NtStreamer.Rtsp.Transport;
using System.Buffers;
using System.Net.Sockets;
using System.Text;

namespace NtStreamer.Rtsp.Session;

/// <summary>
/// RTSP-сессия одного TCP-клиента (RFC 2326).
/// </summary>
internal class RtspSession : TcpSession
{
    private readonly ILogger _logger;
    private readonly IChannelRegistry _channelRegistry;
    private readonly IMetricsSink _metricsSink;
    private readonly RtspRtpParser _parser = new();
    private readonly Dictionary<string, Func<RtspRequestMessage, Task>> _rtspMessageHandle;

    private readonly object _stateLock = new();
    private string? _sessionId;
    private IMediaChannel? _channel;
    private readonly Dictionary<string, PendingTrackBinding> _pendingBindings = new(StringComparer.OrdinalIgnoreCase);
    private RtspRtpSubscriber? _subscriber;
    private ConnectionMetricsReporter? _connection;
    private readonly Action<string> _onChannelRemoved;

    private int _nextDynamicPayloadType = 96;
    private readonly Dictionary<string, byte> _trackPayloadTypes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Последний абсолютный REQUEST-URI сессии — якорь для относительных ссылок и <c>*</c>
    /// (RFC 2326 §1.3: первый запрос всегда абсолютный, дальнейшие могут быть относительными
    /// к Content-Base).
    /// </summary>
    private Uri? _contentBase;

    /// <summary>Абсолютный адрес запроса: звёздчик и относительные ссылки раскрываются через Content-Base.</summary>
    private Uri ResolveRequestUri(RtspRequestMessage message)
    {
        lock (_stateLock)
        {
            var raw = message.RtspUri;

            if (!message.RequestUriIsWildcard && raw.IsAbsoluteUri)
            {
                _contentBase = raw;
                return raw;
            }

            if (_contentBase is { } anchor)
            {
                if (message.RequestUriIsWildcard)
                    return anchor;

                // Uri(base, relative) сам различает "/abs" (от корня хоста) и "rel" (от пути Content-Base).
                return new Uri(anchor, raw);
            }

            return raw.IsAbsoluteUri ? raw : new Uri("rtsp://127.0.0.1/");
        }
    }

    public RtspSession(TcpServer server, IChannelRegistry channelRegistry, IMetricsSink metricsSink, ILogger logger) : base(server)
    {
        _logger = logger;
        _channelRegistry = channelRegistry;
        _metricsSink = metricsSink;
        _parser.OnNewRtspMessage += OnNewRtspMessage;
        _parser.OnInterleavedFrame += OnInterleavedFrame;
        _onChannelRemoved = OnChannelRemoved;
        _channelRegistry.ChannelRemoved += _onChannelRemoved;
        _rtspMessageHandle = new Dictionary<string, Func<RtspRequestMessage, Task>>(StringComparer.OrdinalIgnoreCase)
        {
            ["OPTIONS"] = HandleOptions,
            ["DESCRIBE"] = HandleDescribe,
            ["SETUP"] = HandleSetup,
            ["PLAY"] = HandlePlay,
            ["PAUSE"] = HandlePause,
            ["TEARDOWN"] = HandleTeardown
        };
    }

    protected override void OnConnected()
    {
        var remoteEndPoint = Socket?.RemoteEndPoint?.ToString() ?? "unknown";
        _connection = new ConnectionMetricsReporter(_metricsSink, Guid.NewGuid().ToString());
        _connection.Opened(StreamTransport.Rtsp, remoteEndPoint);
        _logger.LogInformation("Client {Id} from {Ip} connected", Id, remoteEndPoint);
    }

    protected override void OnDisconnected()
    {
        if (!IsSocketDisposed)
            _logger.LogInformation("Client {Id} from {Ip} disconnected", Id, Socket?.RemoteEndPoint);
        else
            _logger.LogInformation("Client {Id} disconnected", Id);

        _channelRegistry.ChannelRemoved -= _onChannelRemoved;
        TryUnsubscribe();

        if (_connection != null)
        {
            _connection.Closed();
            _connection = null;
        }
    }

    protected override void OnReceived(byte[] buffer, long offset, long size)
    {
        _connection?.Received((int)size);
        try
        {
            _parser.Parse(buffer, (int)offset, (int)size);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RTSP parse error from client {Id}", Id);
            Disconnect();
        }
    }

    protected override void OnError(SocketError error)
    {
        _logger.LogWarning("RTSP TCP session {Id} caught an error: {Error}", Id, error);
    }

    /// <summary>
    /// Interleaved RTP/RTCP от клиента (обычно RTCP receiver report). Разбираем RR/SR ради
    /// статистики приёма (потери/джиттер) и заодно засчитываем кадр как признак живости клиента.
    /// </summary>
    private void OnInterleavedFrame(byte channel, byte[] data)
    {
        var reports = Rtp.Rtcp.ParseReports(data);
        if (reports.Count == 0)
        {
            _logger.LogTrace("RTSP < interleaved frame: channel={Channel} len={Len}", channel, data.Length);
            return;
        }

        foreach (var rb in reports)
        {
            _logger.LogDebug(
                "RTCP {Kind} from client {Id}: source=0x{Source:X8} lost={LostPct:F1}% (cum={Cum}) jitter={Jitter}",
                rb.PacketType == Rtp.Rtcp.PtSenderReport ? "SR" : "RR",
                Id, rb.SourceSsrc, rb.FractionLost * 100.0 / 256.0, rb.CumulativeLost, rb.Jitter);
        }
    }

    private void OnChannelRemoved(string path)
    {
        IMediaChannel? channel;
        lock (_stateLock)
        {
            channel = _channel;
        }

        if (channel != null && channel.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Channel '{Path}' removed, disconnecting client {Id}", path, Id);
            TryUnsubscribe();
            Disconnect();
        }
    }

    private void OnNewRtspMessage(RtspRequestMessage message)
    {
        _logger.LogDebug("RTSP < {Method} {Uri} CSeq={CSeq}", message.Method, message.RtspUri, message.CSeq);

        if (_rtspMessageHandle.TryGetValue(message.Method, out var handler))
        {
            try
            {
                handler(message).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error handling RTSP {Method} from client {Id}", message.Method, Id);
                SendSimpleResponse(message, 500);
            }
        }
        else
        {
            _logger.LogWarning("Unsupported RTSP method {Method} from client {Id}", message.Method, Id);
            SendSimpleResponse(message, 501); // Not Implemented
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // OPTIONS
    // ─────────────────────────────────────────────────────────────────────

    private Task HandleOptions(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        response.Headers[RtspHeaderNames.Public] = "OPTIONS, DESCRIBE, SETUP, PLAY, PAUSE, TEARDOWN";
        SendRtsp(response);
        return Task.CompletedTask;
    }

    // ─────────────────────────────────────────────────────────────────────
    // DESCRIBE
    // ─────────────────────────────────────────────────────────────────────

    private Task HandleDescribe(RtspRequestMessage message)
    {
        var requestUri = ResolveRequestUri(message);
        var urlParser = new UrlParser(requestUri.ToString());
        var path = NormalizePath(urlParser.Path);

        var channel = _channelRegistry.TryGetChannel(path);
        if (channel == null || channel.Tracks.Count == 0)
        {
            _logger.LogWarning("DESCRIBE {Path}: channel not found / no producer", path);
            SendSimpleResponse(message, 404);
            return Task.CompletedTask;
        }

        // Ждём, пока продьюсер не выдаст конфиги (SPS/PPS / AudioSpecificConfig)
        // для всех треков канала. Без этого SDP бесполезен и ffmpeg отвалится.
        if (!WaitTracksReady(channel, TimeSpan.FromSeconds(5)))
        {
            _logger.LogWarning("DESCRIBE {Path}: tracks are not ready (no SPS/PPS yet)", path);
            SendSimpleResponse(message, 503); // Service Unavailable
            return Task.CompletedTask;
        }

        lock (_stateLock)
        {
            _channel = channel;
        }

        var sdp = BuildSdp(channel);
        if (sdp.Length == 0)
        {
            SendSimpleResponse(message, 503);
            return Task.CompletedTask;
        }

        var response = message.CreateResponse();
        response.Headers[RtspHeaderNames.ContentType] = "application/sdp";
        response.Headers[RtspHeaderNames.ContentBase] = requestUri.ToString().TrimEnd('/') + "/";
        var sdpBytes = Encoding.ASCII.GetBytes(sdp);
        SendRtsp(response, sdpBytes);
        return Task.CompletedTask;
    }

    private static bool WaitTracksReady(IMediaChannel channel, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (channel.Tracks.Count > 0 && channel.Tracks.All(t => t.IsConfigReady))
                return true;
            Thread.Sleep(20);
        }
        return channel.Tracks.Count > 0 && channel.Tracks.All(t => t.IsConfigReady);
    }

    private string BuildSdp(IMediaChannel channel)
    {
        var sb = new StringBuilder();
        sb.Append("v=0\r\n");
        sb.Append("o=- 0 0 IN IP4 0.0.0.0\r\n");
        sb.Append("s=").Append(channel.Path).Append("\r\n");
        sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("t=0 0\r\n");
        sb.Append("a=control:*\r\n");

        _trackPayloadTypes.Clear();
        bool any = false;
        foreach (var track in channel.Tracks)
        {
            if (!track.IsConfigReady)
                continue;

            int pt = track.StaticPayloadType ?? GetNextDynamicPayloadType();
            _trackPayloadTypes[track.TrackId] = (byte)pt;
            sb.Append(track.BuildSdpMediaSection(pt));
            any = true;
        }
        return any ? sb.ToString() : string.Empty;
    }

    private int GetNextDynamicPayloadType()
    {
        var current = Interlocked.Increment(ref _nextDynamicPayloadType);
        return current - 1;
    }

    // ─────────────────────────────────────────────────────────────────────
    // SETUP
    // ─────────────────────────────────────────────────────────────────────

    private Task HandleSetup(RtspRequestMessage message)
    {
        var requestUri = ResolveRequestUri(message);
        var channel = _channel;
        if (channel == null)
        {
            var urlParser = new UrlParser(requestUri.ToString());
            var path = NormalizePath(StripTrackSuffix(urlParser.Path));
            channel = _channelRegistry.TryGetChannel(path);
            if (channel == null)
            {
                SendSimpleResponse(message, 404);
                return Task.CompletedTask;
            }
            lock (_stateLock)
            {
                _channel = channel;
            }
        }

        var trackId = ExtractTrackId(requestUri.ToString());
        if (string.IsNullOrEmpty(trackId))
        {
            SendSimpleResponse(message, 400);
            return Task.CompletedTask;
        }

        var track = channel.GetTrackById(trackId);
        if (track == null)
        {
            SendSimpleResponse(message, 404);
            return Task.CompletedTask;
        }

        if (!message.Headers.TryGetValue(RtspHeaderNames.Transport, out var transportLine) || transportLine == null)
        {
            SendSimpleResponse(message, 400);
            return Task.CompletedTask;
        }

        RtspTransport transport;
        try
        {
            transport = RtspTransport.Parse(transportLine);
        }
        catch
        {
            SendSimpleResponse(message, 461); // Unsupported transport
            return Task.CompletedTask;
        }

        if (transport.LowerTransport != RtspTransport.LowerTransportType.TCP || transport.Interleaved == null)
        {
            _logger.LogWarning("SETUP rejected: only RTP/AVP/TCP interleaved is supported (got {Transport})", transportLine);
            SendSimpleResponse(message, 461);
            return Task.CompletedTask;
        }

        byte rtpChannel = (byte)transport.Interleaved.First;
        byte rtcpChannel = (byte)(transport.Interleaved.IsSecondPortPresent ? transport.Interleaved.Second : (transport.Interleaved.First + 1));

        var clockRate = (uint)Math.Max(1, track.TimebaseDen);
        var rtpState = new RtpStreamState(clockRate);

        if (!_trackPayloadTypes.TryGetValue(trackId, out var payloadType))
        {
            payloadType = track.StaticPayloadType.HasValue
                ? (byte)track.StaticPayloadType.Value
                : (byte)Interlocked.Increment(ref _nextDynamicPayloadType);
            _trackPayloadTypes[trackId] = payloadType;
        }

        var packetizer = RtpPacketizer.Create(track, payloadType);

        var binding = new PendingTrackBinding
        {
            Track = track,
            RtpChannel = rtpChannel,
            RtcpChannel = rtcpChannel,
            State = rtpState,
            Packetizer = packetizer
        };

        lock (_stateLock)
        {
            _pendingBindings[trackId] = binding;
            if (_sessionId == null)
                _sessionId = Id.ToString("N").Substring(0, 16);
        }

        var response = message.CreateResponse();
        response.Session = _sessionId;
        response.Headers[RtspHeaderNames.Transport] =
            $"RTP/AVP/TCP;unicast;interleaved={rtpChannel}-{rtcpChannel};ssrc={rtpState.Ssrc:X8}";
        SendRtsp(response);
        return Task.CompletedTask;
    }

    // ─────────────────────────────────────────────────────────────────────
    // PLAY
    // ─────────────────────────────────────────────────────────────────────

    private Task HandlePlay(RtspRequestMessage message)
    {
        IMediaChannel? channel;
        List<PendingTrackBinding> bindings;
        lock (_stateLock)
        {
            channel = _channel;
            bindings = _pendingBindings.Values.ToList();
        }

        if (channel == null || bindings.Count == 0)
        {
            SendSimpleResponse(message, 455); // Method Not Valid in This State
            return Task.CompletedTask;
        }

        if (_subscriber != null)
        {
            SendSimpleResponse(message, 200);
            return Task.CompletedTask;
        }

        var subscriberBindings = new List<RtspRtpSubscriber.TrackBinding>(bindings.Count);
        foreach (var b in bindings)
        {
            subscriberBindings.Add(new RtspRtpSubscriber.TrackBinding
            {
                TrackIndex = b.Track.Index,
                RtpChannel = b.RtpChannel,
                RtcpChannel = b.RtcpChannel,
                State = b.State,
                Packetizer = b.Packetizer,
            });
        }

        var subscriber = new RtspRtpSubscriber(
            channel,
            subscriberId: $"rtsp:{Id:N}",
            bindings: subscriberBindings,
            sendDelegate: SendInterleaved,
            connectionId: _connection?.ConnectionId ?? string.Empty,
            connection: _connection,
            logger: _logger);

        try
        {
            channel.Subscribe(subscriber);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to subscribe RTSP client {Id} to channel {Channel}", Id, channel.Path);
            SendSimpleResponse(message, 503);
            return Task.CompletedTask;
        }

        _subscriber = subscriber;

        var rtpInfoParts = new List<string>(bindings.Count);
        // RTP-Info строится от абсолютного адреса сессии: PLAY может прийти как «*» или
        // относительной ссылкой — берём якорь из SETUP/DESCRIBE.
        var baseUri = ResolveRequestUri(message).ToString().TrimEnd('/');
        foreach (var b in bindings)
        {
            rtpInfoParts.Add($"url={baseUri}/{b.Track.TrackId};seq={(ushort)(b.State.LastSequence + 1)};rtptime={b.State.BaseTimestamp}");
        }

        var response = message.CreateResponse();
        response.Session = _sessionId;
        response.Headers[RtspHeaderNames.Range] = "npt=0.000-";
        if (rtpInfoParts.Count > 0)
            response.Headers["RTP-Info"] = string.Join(",", rtpInfoParts);
        SendRtsp(response);
        return Task.CompletedTask;
    }

    // ─────────────────────────────────────────────────────────────────────
    // PAUSE / TEARDOWN
    // ─────────────────────────────────────────────────────────────────────

    private Task HandlePause(RtspRequestMessage message)
    {
        TryUnsubscribe();
        SendSimpleResponse(message, 200);
        return Task.CompletedTask;
    }

    private Task HandleTeardown(RtspRequestMessage message)
    {
        TryUnsubscribe();
        SendSimpleResponse(message, 200);
        Disconnect();
        return Task.CompletedTask;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────────────────────────────

    private void TryUnsubscribe()
    {
        RtspRtpSubscriber? sub;
        IMediaChannel? channel;
        lock (_stateLock)
        {
            sub = _subscriber;
            channel = _channel;
            _subscriber = null;
        }

        if (sub != null && channel != null)
        {
            try
            { channel.Unsubscribe(sub); }
            catch { /* ignore */ }
            try
            { sub.Dispose(); }
            catch { /* ignore */ }
        }
    }

    private void SendSimpleResponse(RtspRequestMessage message, int code)
    {
        var resp = message.CreateResponse();
        resp.ReturnCode = code;
        if (_sessionId != null)
            resp.Session = _sessionId;
        SendRtsp(resp);
    }

    /// <summary>
    /// Сериализует RTSP-ответ без лишних символов. Содержит CSeq (берётся из request
    /// в <see cref="RtspRequestMessage.CreateResponse"/>) и Content-Length, если есть body.
    /// </summary>
    private bool SendRtsp(RtspResponseMessage response, byte[]? body = null)
    {
        var bodyLen = body?.Length ?? 0;
        if (bodyLen > 0)
            response.Headers["Content-Length"] = bodyLen.ToString(System.Globalization.CultureInfo.InvariantCulture);
        else
            response.Headers.Remove("Content-Length");

        var sb = new StringBuilder(256);
        sb.Append(response.Command).Append("\r\n");
        foreach (var (key, value) in response.Headers)
            sb.Append(key).Append(": ").Append(value).Append("\r\n");
        sb.Append("\r\n");

        var head = Encoding.ASCII.GetBytes(sb.ToString());
        var total = head.Length + bodyLen;

        if (!IsConnected || IsSocketDisposed)
            return false;

        var buf = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            System.Buffer.BlockCopy(head, 0, buf, 0, head.Length);
            if (bodyLen > 0)
                System.Buffer.BlockCopy(body!, 0, buf, head.Length, bodyLen);

            _logger.LogDebug("RTSP > {Status} CSeq={CSeq} bodyLen={Body}", response.Command, response.CSeq, bodyLen);
            return SendAsync(buf, 0, total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    /// <summary>
    /// Делегат для <see cref="RtspRtpSubscriber"/>. NetCoreServer SendAsync — thread-safe
    /// (внутри кладёт в очередь под локом), поэтому ОК вызывать из воркера подписчика.
    /// </summary>
    private bool SendInterleaved(ReadOnlySpan<byte> frame)
    {
        if (IsSocketDisposed || !IsConnected)
            return false;
        //   if (!IsConnected || IsSocketDisposed) return false;
        var tmp = ArrayPool<byte>.Shared.Rent(frame.Length);
        try
        {
            frame.CopyTo(tmp);
            return SendAsync(tmp, 0, frame.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(tmp);
        }
    }

    private static string NormalizePath(string p)
    {
        if (string.IsNullOrEmpty(p))
            return "/";
        p = p.Trim('/').Trim('\\');
        return StripTrackSuffix(p);
    }

    private static string StripTrackSuffix(string p)
    {
        var idx = p.LastIndexOf('/');
        if (idx < 0)
            return p;
        var last = p.AsSpan(idx + 1);
        if (last.StartsWith("trackID=") || last.StartsWith("track"))
            return p.Substring(0, idx);
        return p;
    }

    private static string ExtractTrackId(string uri)
    {
        var idx = uri.LastIndexOf('/');
        if (idx < 0)
            return string.Empty;
        var last = uri.Substring(idx + 1);
        var qIdx = last.IndexOf('?');
        if (qIdx >= 0)
            last = last.Substring(0, qIdx);
        return last;
    }

    /// <summary>
    /// Промежуточное состояние трека между SETUP и PLAY.
    /// </summary>
    private sealed class PendingTrackBinding
    {
        public required MediaTrack Track { get; init; }
        public required byte RtpChannel { get; init; }
        public required byte RtcpChannel { get; init; }
        public required RtpStreamState State { get; init; }
        public required RtpPacketizer Packetizer { get; init; }
    }
}


