using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Connection;
using NtStreamer.WebRtc.Codec;
using SIPSorcery.Net;

namespace NtStreamer.WebRtc.Session;

public sealed class WebRtcPeerSession : IDisposable
{
    private readonly IMediaChannel _channel;
    private readonly ConnectionRegistry _connectionRegistry;
    private readonly ILogger _logger;
    private readonly string _sessionId;
    private readonly string _connectionId;

    private RTCPeerConnection? _peerConnection;
    private WebRtcSubscriber? _subscriber;
    private ConnectionMetrics? _connectionMetrics;
    private IReadOnlyList<MediaTrack>? _compatibleTracks;
    private volatile bool _disposed;

    public string SessionId => _sessionId;
    public RTCPeerConnectionState ConnectionState => _peerConnection?.connectionState ?? RTCPeerConnectionState.closed;

    public WebRtcPeerSession(
        IMediaChannel channel,
        ConnectionRegistry connectionRegistry,
        ILogger logger)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _connectionRegistry = connectionRegistry ?? throw new ArgumentNullException(nameof(connectionRegistry));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _sessionId = Guid.NewGuid().ToString("N")[..16];
        _connectionId = $"webrtc:{_sessionId}";
    }

    public string? ValidateCodecs()
    {
        _compatibleTracks = CodecCompatibility.GetCompatibleTracks(_channel.Tracks);

        if (_compatibleTracks.Count == 0)
        {
            var unsupported = _channel.Tracks
                .Select(CodecCompatibility.GetUnsupportedCodecMessage)
                .Where(m => m != null)
                .ToList();

            return $"No compatible tracks found. {string.Join("; ", unsupported)}";
        }

        return null;
    }

    public RTCPeerConnection CreatePeerConnection(int minUdpPort, int maxUdpPort)
    {
        var config = new RTCConfiguration
        {
            iceTransportPolicy = RTCIceTransportPolicy.all,
        };

        _peerConnection = new RTCPeerConnection(config);

        _peerConnection.onconnectionstatechange += OnConnectionStateChanged;

        _connectionMetrics = _connectionRegistry.CreateConnection("webrtc", _sessionId);

        return _peerConnection;
    }

    public RTCSessionDescriptionInit CreateAnswer(RTCSessionDescriptionInit offer)
    {
        if (_peerConnection == null)
            throw new InvalidOperationException("Peer connection not created");

        _logger.LogInformation("Adding {Count} tracks before setting remote description", _compatibleTracks!.Count);

        foreach (var track in _compatibleTracks!)
        {
            if (!CodecCompatibility.TryGetFormat(track, out var format))
                continue;

            var mediaTrack = new MediaStreamTrack(
                track is VideoTrack ? SDPMediaTypesEnum.video : SDPMediaTypesEnum.audio,
                false,
                new List<SDPAudioVideoMediaFormat> { format },
                MediaStreamStatusEnum.SendOnly);

            _logger.LogInformation("Adding track: {MediaType} codec={Codec}", track.MediaType, track.SdpCodecName);
            _peerConnection.addTrack(mediaTrack);
        }

        var result = _peerConnection.setRemoteDescription(offer);
        if (result != SetDescriptionResultEnum.OK)
        {
            _logger.LogError("Failed to set remote description: {Result}", result);
            throw new InvalidOperationException($"Failed to set remote description: {result}");
        }

        _logger.LogInformation("Remote description set, creating answer");

        var answer = _peerConnection.createAnswer();
        _peerConnection.setLocalDescription(answer);

        _logger.LogInformation("Answer created and local description set");

        return answer;
    }

    public void AddIceCandidate(RTCIceCandidateInit candidate)
    {
        _peerConnection?.addIceCandidate(candidate);
    }

    public void StartStreaming()
    {
        if (_peerConnection == null || _compatibleTracks == null)
            throw new InvalidOperationException("Session not initialized");

        _subscriber = new WebRtcSubscriber(
            _channel,
            $"webrtc:{_sessionId}",
            _peerConnection,
            _compatibleTracks,
            _connectionMetrics,
            queueCapacity: 512,
            logger: _logger,
            connectionId: _connectionId);

        _channel.Subscribe(_subscriber);
    }

    private void OnConnectionStateChanged(RTCPeerConnectionState state)
    {
        _logger.LogDebug("WebRTC peer {SessionId} state changed to {State}", _sessionId, state);

        if (state == RTCPeerConnectionState.connected)
        {
            StartStreaming();
        }
        else if (state is RTCPeerConnectionState.closed or RTCPeerConnectionState.failed or RTCPeerConnectionState.disconnected)
        {
            Cleanup();
        }
    }

    private void Cleanup()
    {
        if (_subscriber != null)
        {
            try
            {
                _channel.Unsubscribe(_subscriber);
                _subscriber.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error cleaning up subscriber for {SessionId}", _sessionId);
            }
            _subscriber = null;
        }

        if (_connectionMetrics != null)
        {
            _connectionRegistry.RemoveConnection(_connectionId);
            _connectionMetrics = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Cleanup();

        if (_peerConnection != null)
        {
            try
            {
                if (_peerConnection.connectionState != RTCPeerConnectionState.closed)
                {
                    _peerConnection.Close("session disposed");
                }
                _peerConnection.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error disposing peer connection for {SessionId}", _sessionId);
            }
            _peerConnection = null;
        }
    }
}
