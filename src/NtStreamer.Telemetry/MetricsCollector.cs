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

    /// <summary>
    /// Подписчик-группа (общий мьюксер) в метриках заменяется своими конечными клиентами:
    /// для канала он один получатель пакетов, а для отчёта — N зрителей.
    /// </summary>
    private static IEnumerable<ISubscriberIdentity> Expand(IMediaSubscriber subscriber) =>
        subscriber is ISubscriberGroup group ? group.GetMembers() : [subscriber];

    public ChannelMetrics? GetChannelMetrics(string channelPath)
    {
        var channel = _channels.TryGetChannel(channelPath);
        if (channel == null)
            return null;

        var trackMetrics = channel.GetAllTrackMetrics();
        var subscriberMetrics = new List<SubscriberMetrics>();

        foreach (var sub in channel.GetSubscribers().SelectMany(Expand))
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
                    DroppedPackets = sub.DroppedPackets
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
                    new KeyValuePair<string, object?>("codec", track.Codec.ToString()));
            }
        }
    }

    public IEnumerable<Measurement<int>> GetSubscriberCounts()
    {
        var connectionIds = _channels.GetChannels()
            .SelectMany(ch => ch.GetSubscribers())
            .SelectMany(Expand)
            .Select(sub => sub.ConnectionId)
            .ToList();

        var grouped = connectionIds
            .GroupBy(connectionId =>
            {
                var connection = _connections.GetConnection(connectionId);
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
