using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Channels;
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

        var trackMetrics = BuildTracks(channel);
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

        // «Общий битрейт канала» = битрейт стадии публикации (что реально уходит зрителям).
        var totalBitrate = channel.Stages
            .Where(s => s.Stage == MetricsStage.Channel)
            .Sum(s => s.Bitrate);

        return new ChannelMetrics
        {
            ChannelPath = channelPath,
            TotalBitrate = totalBitrate,
            SourceReconnects = channel.SourceReconnects,
            Tracks = trackMetrics,
            Subscribers = subscriberMetrics,
            SubscribersByProtocol = subscriberMetrics
                .GroupBy(s => s.Protocol)
                .ToDictionary(g => g.Key, g => g.Count())
        };
    }

    /// <summary>
    /// Собирает треки из снимка: метаданные из <c>TrackInfos</c> + разрез по стадиям из <c>Stages</c>,
    /// сгруппированный по индексу трека. Трек может существовать в стадиях без объявленных метаданных
    /// (метаданные — best-effort), и наоборот.
    /// </summary>
    private static IReadOnlyList<TrackMetrics> BuildTracks(IChannelMetricsSnapshot channel)
    {
        var stagesByTrack = channel.Stages
            .GroupBy(s => s.TrackIndex)
            .ToDictionary(g => g.Key, g => g.ToList());

        var trackIndices = new SortedSet<int>(channel.TrackInfos.Select(i => i.TrackIndex));
        foreach (var idx in stagesByTrack.Keys)
            trackIndices.Add(idx);

        var infoByTrack = channel.TrackInfos.ToDictionary(i => i.TrackIndex);

        var result = new List<TrackMetrics>(trackIndices.Count);
        foreach (var idx in trackIndices)
        {
            infoByTrack.TryGetValue(idx, out var info);
            stagesByTrack.TryGetValue(idx, out var stages);

            result.Add(new TrackMetrics
            {
                TrackIndex = idx,
                MediaType = info?.MediaType ?? default,
                Codec = info?.Codec ?? default,
                Width = info?.Width ?? 0,
                Height = info?.Height ?? 0,
                FrameRate = info?.FrameRate ?? 0,
                SampleRate = info?.SampleRate ?? 0,
                Channels = info?.Channels ?? 0,
                Stages = (stages ?? []).Select(s => new StageMetrics
                {
                    Stage = s.Stage,
                    TotalItems = s.TotalItems,
                    TotalBytes = s.TotalBytes,
                    Bitrate = s.Bitrate,
                    AvgDuration = s.AvgDuration,
                    MinDuration = s.MinDuration,
                    MaxDuration = s.MaxDuration,
                    Errors = s.Errors
                }).ToList()
            });
        }
        return result;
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
