using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Channels;
using OpenTelemetry;
using System.Diagnostics.Metrics;

namespace NtStreamer.Telemetry;

public class MetricsCollector : IMetricsCollector
{
    private readonly IConnectionRegistry _connections;
    private readonly IChannelMetricsSource _channels;

    public MetricsCollector(IConnectionRegistry connections, IChannelMetricsSource channels)
    {
        _connections = connections;
        _channels = channels;
    }

    public ChannelMetrics? GetChannelMetrics(string channelPath)
    {
        var channel = _channels.TryGetChannel(channelPath);
        if (channel == null)
            return null;

        var trackMetrics = channel.GetAllTrackMetrics();
        var subscribers = channel.GetSubscribers().ToList();
        var subscriberMetrics = new List<SubscriberMetrics>();

        foreach (var sub in subscribers)
        {
            var connection = _connections.GetConnection(sub.ConnectionId);
            if (connection != null)
            {
                subscriberMetrics.Add(new SubscriberMetrics
                {
                    SubscriberId = sub.SubscriberId,
                    Protocol = connection.Protocol,
                    RemoteEndPoint = connection.RemoteEndPoint,
                    ConnectedAt = connection.ConnectedAt,
                    BytesSent = connection.BytesSent,
                    BytesReceived = connection.BytesReceived,
                    MediaBytesSent = connection.MediaBytesSent,
                    MediaPacketsSent = connection.MediaPacketsSent,
                    DroppedPackets = (sub as MediaSubscriberBase)?.DroppedPackets ?? 0
                });
            }
        }

        var totalBitrate = trackMetrics.Sum(t => t.Bitrate);

        return new ChannelMetrics
        {
            ChannelPath = channelPath,
            TotalBitrate = totalBitrate,
            Tracks = trackMetrics,
            Subscribers = subscriberMetrics,
            SubscribersByProtocol = subscriberMetrics
                .GroupBy(s => s.Protocol)
                .ToDictionary(g => g.Key, g => g.Count())
        };
    }

    public ServerMetrics GetServerMetrics()
    {
        var channels = _channels.GetChannels().ToList();
        var channelMetrics = new List<ChannelMetrics>();
        var allSubscribers = new List<SubscriberMetrics>();
        double totalBitrate = 0;

        foreach (var channel in channels)
        {
            var metrics = GetChannelMetrics(channel.Path);
            if (metrics != null)
            {
                channelMetrics.Add(metrics);
                allSubscribers.AddRange(metrics.Subscribers);
                totalBitrate += metrics.TotalBitrate;
            }
        }

        return new ServerMetrics
        {
            TotalChannels = channels.Count,
            TotalSubscribers = allSubscribers.Count,
            TotalBitrate = totalBitrate,
            SubscribersByProtocol = allSubscribers
                .GroupBy(s => s.Protocol)
                .ToDictionary(g => g.Key, g => g.Count()),
            Channels = channelMetrics
        };
    }

    public IEnumerable<Measurement<double>> GetBitrates()
    {
        foreach (var channel in _channels.GetChannels())
        {
            var trackMetrics = channel.GetAllTrackMetrics();
            foreach (var track in trackMetrics)
            {
                yield return new Measurement<double>(
                    track.Bitrate,
                    new KeyValuePair<string, object?>("channel", channel.Path),
                    new KeyValuePair<string, object?>("track_index", track.TrackIndex),
                    new KeyValuePair<string, object?>("codec", track.Codec));
            }
        }
    }

    public IEnumerable<Measurement<int>> GetSubscriberCounts()
    {
        var allSubscribers = _channels.GetChannels()
            .SelectMany(ch => ch.GetSubscribers())
            .ToList();

        var grouped = allSubscribers
            .GroupBy(sub =>
            {
                var connection = _connections.GetConnection(sub.ConnectionId);
                return connection?.Protocol ?? "unknown";
            });

        foreach (var group in grouped)
        {
            yield return new Measurement<int>(
                group.Count(),
                new KeyValuePair<string, object?>("protocol", group.Key));
        }
    }
}
