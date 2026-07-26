using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Connection;
using NtStreamer.WebRtc.Serialization;
using NtStreamer.WebRtc.Session;
using NtStreamer.WebRtc.Signaling;
using SIPSorcery.Net;

namespace NtStreamer.WebRtc.Signaling;

public class WebSocketSignalingHandler
{
    private readonly IChannelRegistry _channelRegistry;
    private readonly ConnectionRegistry _connectionRegistry;
    private readonly int _minUdpPort;
    private readonly int _maxUdpPort;
    private readonly ILoggerFactory _loggerFactory;

    public WebSocketSignalingHandler(
        IChannelRegistry channelRegistry,
        ConnectionRegistry connectionRegistry,
        int minUdpPort,
        int maxUdpPort,
        ILoggerFactory loggerFactory)
    {
        _channelRegistry = channelRegistry;
        _connectionRegistry = connectionRegistry;
        _minUdpPort = minUdpPort;
        _maxUdpPort = maxUdpPort;
        _loggerFactory = loggerFactory;
    }

    public async Task ProcessConnectionAsync(WebSocket webSocket, string channelPath, CancellationToken cancellationToken)
    {
        var logger = _loggerFactory.CreateLogger<WebSocketSignalingHandler>();
        logger.LogInformation("Processing WebSocket connection for channel: {ChannelPath}", channelPath);
        
        var channel = _channelRegistry.TryGetChannel(channelPath);
        if (channel == null)
        {
            logger.LogWarning("Channel not found: {ChannelPath}", channelPath);
            await SendErrorAsync(webSocket, $"Channel '{channelPath}' not found", cancellationToken);
            await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Channel not found", cancellationToken);
            return;
        }

        logger.LogInformation("Channel found: {ChannelPath}, tracks count: {TracksCount}", 
            channelPath, channel.Tracks.Count);

        using var session = new WebRtcPeerSession(channel, _connectionRegistry, logger);

        var codecError = session.ValidateCodecs();
        if (codecError != null)
        {
            logger.LogWarning("Codec validation failed: {Error}", codecError);
            await SendErrorAsync(webSocket, codecError, cancellationToken);
            await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Unsupported codec", cancellationToken);
            return;
        }

        logger.LogInformation("Codecs validated, creating peer connection");
        var peerConnection = session.CreatePeerConnection(_minUdpPort, _maxUdpPort);
        logger.LogInformation("Peer connection created, session ID: {SessionId}", session.SessionId);

        var signalingState = new SignalingState();

        peerConnection.onicecandidate += (candidate) =>
        {
            if (candidate != null && !string.IsNullOrEmpty(candidate.candidate))
            {
                var msg = new SignalingMessageBase
                {
                    Type = "ice-candidate",
                    Candidate = candidate.candidate,
                    SdpMid = candidate.sdpMid,
                    SdpMLineIndex = candidate.sdpMLineIndex
                };

                if (signalingState.AnswerSent)
                {
                    _ = SendJsonAsync(webSocket, msg, cancellationToken);
                }
                else
                {
                    logger.LogDebug("Buffering ICE candidate (answer not sent yet)");
                    signalingState.PendingCandidates.Add(msg);
                }
            }
        };

        var buffer = new byte[8192];
        try
        {
            logger.LogInformation("Starting WebSocket message loop");
            while (webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                var result = await webSocket.ReceiveAsync(buffer, cancellationToken);
                logger.LogDebug("Received message: Type={Type}, Count={Count}, CloseStatus={CloseStatus}", 
                    result.MessageType, result.Count, result.CloseStatus);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    logger.LogInformation("Client initiated close");
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var json = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    logger.LogDebug("Received JSON: {Json}", json);
                    await HandleMessageAsync(session, peerConnection, webSocket, json, cancellationToken, signalingState);
                }
            }
        }
        catch (WebSocketException ex)
        {
            logger.LogWarning(ex, "WebSocket error for session {SessionId}", session.SessionId);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (webSocket.State == WebSocketState.Open)
            {
                await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
            }
        }
    }

    private async Task HandleMessageAsync(
        WebRtcPeerSession session,
        RTCPeerConnection peerConnection,
        WebSocket webSocket,
        string json,
        CancellationToken cancellationToken,
        SignalingState signalingState)
    {
        var logger = _loggerFactory.CreateLogger<WebSocketSignalingHandler>();

        try
        {
            var msg = JsonSerializer.Deserialize(json, WebRtcJsonContext.Default.SignalingMessageBase);
            if (msg == null)
            {
                logger.LogWarning("Failed to deserialize message");
                await SendErrorAsync(webSocket, "Invalid message format", cancellationToken);
                return;
            }

            logger.LogInformation("Processing message type: {Type}", msg.Type);
            
            switch (msg.Type)
            {
                case "offer":
                    if (string.IsNullOrEmpty(msg.Sdp))
                    {
                        logger.LogWarning("Empty SDP offer received");
                        await SendErrorAsync(webSocket, "SDP offer is empty", cancellationToken);
                        return;
                    }

                    logger.LogInformation("Creating answer for offer, SDP length: {Length}", msg.Sdp.Length);
                    logger.LogDebug("Received SDP offer:\n{Sdp}", msg.Sdp);

                    var offer = new RTCSessionDescriptionInit
                    {
                        type = RTCSdpType.offer,
                        sdp = msg.Sdp
                    };

                    var answer = session.CreateAnswer(offer);

                    logger.LogInformation("Answer created, sending to client");
                    logger.LogDebug("Sending SDP answer:\n{Sdp}", answer.sdp);

                    await SendJsonAsync(webSocket, new SignalingMessageBase
                    {
                        Type = "answer",
                        Sdp = answer.sdp.ToString()
                    }, cancellationToken);

                    signalingState.AnswerSent = true;

                    if (signalingState.PendingCandidates.Count > 0)
                    {
                        logger.LogInformation("Flushing {Count} buffered ICE candidates", signalingState.PendingCandidates.Count);
                        foreach (var candidate in signalingState.PendingCandidates)
                        {
                            await SendJsonAsync(webSocket, candidate, cancellationToken);
                        }
                        signalingState.PendingCandidates.Clear();
                    }
                    break;

                case "ice-candidate":
                    if (string.IsNullOrEmpty(msg.Candidate))
                    {
                        logger.LogDebug("Empty ICE candidate received, ignoring");
                        return;
                    }

                    logger.LogInformation("Adding ICE candidate: {Candidate}", msg.Candidate);

                    session.AddIceCandidate(new RTCIceCandidateInit
                    {
                        candidate = msg.Candidate,
                        sdpMid = msg.SdpMid,
                        sdpMLineIndex = (ushort)(msg.SdpMLineIndex ?? 0)
                    });
                    break;

                default:
                    logger.LogWarning("Unknown message type: {Type}", msg.Type);
                    await SendErrorAsync(webSocket, $"Unknown message type: {msg.Type}", cancellationToken);
                    break;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error handling signaling message");
            await SendErrorAsync(webSocket, $"Error: {ex.Message}", cancellationToken);
        }
    }

    private class SignalingState
    {
        public bool AnswerSent { get; set; }
        public List<SignalingMessageBase> PendingCandidates { get; } = new();
    }

    private async Task SendJsonAsync(WebSocket webSocket, SignalingMessageBase message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message, WebRtcJsonContext.Default.SignalingMessageBase);
        var bytes = Encoding.UTF8.GetBytes(json);
        await webSocket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
    }

    private async Task SendErrorAsync(WebSocket webSocket, string errorMessage, CancellationToken cancellationToken)
    {
        await SendJsonAsync(webSocket, new SignalingMessageBase
        {
            Type = "error",
            Message = errorMessage
        }, cancellationToken);
    }
}
