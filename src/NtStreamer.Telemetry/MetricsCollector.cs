using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Channels;
using NtStreamer.Telemetry.Metrics;
using OpenTelemetry;
using System.Diagnostics.Metrics;

namespace NtStreamer.Telemetry;

public class MetricsCollector : IMetricsCollector
{
    private readonly IConnectionRegistry _connections;
    private readonly IStreamMetricsCatalog _channels;

    public MetricsCollector(IConnectionRegistry connections, IStreamMetricsCatalog channels)
    {
        _connections = connections;
        _channels = channels;
    }

    /// <summary>
    /// Подписчик-группа (общий мьюксер) в метриках заменяется своими конечными клиентами:
    /// для канала он один получатель пакетов, а для отчёта — N зрителей.
    /// </summary>
    private static IEnumerable<ISubscriberIdentity> Expand(ISubscriberIdentity subscriber) =>
        subscriber is ISubscriberGroup group ? group.GetMembers() : [subscriber];

    public ChannelMetrics? GetChannelMetrics(string channelPath)
    {
        var channel = _channels.TryGetChannel(channelPath);
        if (channel == null)
            return null;

        var trackMetrics = channel.Tracks;
        var subscriberMetrics = new List<SubscriberMetrics>();

        foreach (var sub in channel.Subscribers.SelectMany(Expand))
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
            var metrics = GetChannelMetrics(channel.Channel);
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

    public IEnumerable<Measurement<int>> GetSubscriberCounts()
    {
        var connectionIds = _channels.GetChannels()
            .SelectMany(ch => ch.Subscribers)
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
