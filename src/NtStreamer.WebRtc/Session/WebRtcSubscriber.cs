using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Connection;
using SIPSorcery.Net;

namespace NtStreamer.WebRtc.Session;

public sealed class WebRtcSubscriber : MediaSubscriberBase
{
    private readonly RTCPeerConnection _peerConnection;
    private readonly Dictionary<int, MediaTrack> _trackByIndex;
    private readonly ConnectionMetrics? _connectionMetrics;
    private readonly Dictionary<int, TimeSpan> _lastTimestamps = new();

    public WebRtcSubscriber(
        IMediaChannel channel,
        string subscriberId,
        RTCPeerConnection peerConnection,
        IReadOnlyList<MediaTrack> tracks,
        ConnectionMetrics? connectionMetrics = null,
        int queueCapacity = 512,
        ILogger? logger = null,
        string? connectionId = null)
        : base(channel, subscriberId, tracks.Select(t => t.Index), queueCapacity, logger, connectionId)
    {
        _peerConnection = peerConnection ?? throw new ArgumentNullException(nameof(peerConnection));
        _trackByIndex = tracks.ToDictionary(t => t.Index);
        _connectionMetrics = connectionMetrics;
    }

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        if (!_trackByIndex.TryGetValue(packet.StreamIndex, out var track))
        {
            return ValueTask.CompletedTask;
        }

        uint duration;
        if (_lastTimestamps.TryGetValue(packet.StreamIndex, out var lastTs))
        {
            var delta = packet.Timestamp - lastTs;
            duration = (uint)(delta.TotalSeconds * track.TimebaseDen);
        }
        else
        {
            duration = track is VideoTrack ? 3600u : 960u;
        }
        _lastTimestamps[packet.StreamIndex] = packet.Timestamp;

        var data = packet.Data.ToArray();

        if (track is VideoTrack)
        {
            _peerConnection.SendVideo(duration, data);
        }
        else if (track is AudioTrack)
        {
            _peerConnection.SendAudio(duration, data);
        }

        _connectionMetrics?.RecordSend(data.Length);
        _connectionMetrics?.RecordMediaSend(data.Length);

        return ValueTask.CompletedTask;
    }

    protected override void OnClosed()
    {
        try
        {
            if (_peerConnection.connectionState != RTCPeerConnectionState.closed)
            {
                _peerConnection.Close("subscriber closed");
            }
        }
        catch
        {
        }
    }
}
