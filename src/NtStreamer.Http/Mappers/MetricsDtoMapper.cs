using NtStreamer.Core.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Metrics;

namespace NtStreamer.Http.Mappers;

internal static class MetricsDtoMapper
{
    public static ServerMetricsResponse ToServerMetrics(IStreamMetricsCatalog catalog)
    {
        List<ChannelMetricsResponse> channels = catalog.GetChannels()
            .Select(channel => ToChannelMetrics(channel, catalog))
            .ToList();

        var byProtocol = new Dictionary<NtStreamer.SDK.Models.StreamTransport, int>();
        double totalBitrate = 0;
        foreach (ChannelMetricsResponse channel in channels)
        {
            totalBitrate += channel.TotalBitrate;
            foreach (var (protocol, count) in channel.SubscribersByProtocol)
                byProtocol[protocol] = byProtocol.GetValueOrDefault(protocol) + count;
        }

        return new ServerMetricsResponse
        {
            TotalChannels = channels.Count,
            TotalSubscribers = byProtocol.Values.Sum(),
            TotalBitrate = totalBitrate,
            SubscribersByProtocol = byProtocol,
            Channels = channels
        };
    }

    public static ChannelMetricsResponse ToChannelMetrics(
        IChannelMetricsSnapshot channel,
        IStreamMetricsCatalog catalog,
        bool includeSubscribers = true)
    {
        var subscribers = new List<SubscriberMetricsResponse>();
        var byProtocol = new Dictionary<NtStreamer.SDK.Models.StreamTransport, int>();

        foreach (SubscriberSnapshot subscriber in channel.Subscribers)
        {
            IConnectionMetricsSnapshot? connection = catalog.TryGetConnection(subscriber.ConnectionId);
            if (connection is null)
                continue;

            NtStreamer.SDK.Models.StreamTransport protocol = DtoMapper.ToSdkStreamTransport(connection.Protocol);
            byProtocol[protocol] = byProtocol.GetValueOrDefault(protocol) + 1;

            if (includeSubscribers)
            {
                subscribers.Add(new SubscriberMetricsResponse
                {
                    SubscriberId = subscriber.SubscriberId,
                    Protocol = protocol,
                    RemoteEndPoint = connection.RemoteEndPoint,
                    ConnectedAt = connection.ConnectedAt,
                    BytesSent = connection.BytesSent,
                    BytesReceived = connection.BytesReceived,
                    DroppedPackets = subscriber.DroppedPackets
                });
            }
        }

        return new ChannelMetricsResponse
        {
            ChannelPath = channel.Channel,
            TotalBitrate = MetricsAggregation.ChannelPublishBitrate(channel),
            SourceReconnects = channel.SourceReconnects,
            SubscribersByProtocol = byProtocol,
            Tracks = MapTracks(channel),
            Subscribers = subscribers
        };
    }

    public static ChannelsSummaryResponse ToChannelsSummary(IStreamMetricsCatalog catalog)
    {
        List<ChannelMetricsSummaryResponse> channels = catalog.GetChannels()
            .Select(channel => ToChannelSummary(channel, catalog))
            .ToList();

        var byProtocol = new Dictionary<NtStreamer.SDK.Models.StreamTransport, int>();
        double totalBitrate = 0;
        foreach (ChannelMetricsSummaryResponse channel in channels)
        {
            totalBitrate += channel.TotalBitrate;
            foreach (var (protocol, count) in channel.SubscribersByProtocol)
                byProtocol[protocol] = byProtocol.GetValueOrDefault(protocol) + count;
        }

        return new ChannelsSummaryResponse
        {
            TotalChannels = channels.Count,
            TotalSubscribers = byProtocol.Values.Sum(),
            TotalBitrate = totalBitrate,
            SubscribersByProtocol = byProtocol,
            Channels = channels
        };
    }

    private static ChannelMetricsSummaryResponse ToChannelSummary(
        IChannelMetricsSnapshot channel,
        IStreamMetricsCatalog catalog)
    {
        var byProtocol = new Dictionary<NtStreamer.SDK.Models.StreamTransport, int>();
        foreach (SubscriberSnapshot subscriber in channel.Subscribers)
        {
            IConnectionMetricsSnapshot? connection = catalog.TryGetConnection(subscriber.ConnectionId);
            if (connection is null)
                continue;

            NtStreamer.SDK.Models.StreamTransport protocol = DtoMapper.ToSdkStreamTransport(connection.Protocol);
            byProtocol[protocol] = byProtocol.GetValueOrDefault(protocol) + 1;
        }

        return new ChannelMetricsSummaryResponse
        {
            ChannelPath = channel.Channel,
            TotalBitrate = MetricsAggregation.ChannelPublishBitrate(channel),
            SourceReconnects = channel.SourceReconnects,
            SubscriberCount = byProtocol.Values.Sum(),
            SubscribersByProtocol = byProtocol
        };
    }

    private static List<TrackMetricsResponse> MapTracks(IChannelMetricsSnapshot channel)
    {
        var stagesByTrack = channel.Stages
            .GroupBy(stage => stage.TrackIndex)
            .ToDictionary(group => group.Key, group => group.ToList());
        var infoByTrack = channel.TrackInfos.ToDictionary(info => info.TrackIndex);
        var trackIndices = new SortedSet<int>(infoByTrack.Keys);
        trackIndices.UnionWith(stagesByTrack.Keys);

        var result = new List<TrackMetricsResponse>(trackIndices.Count);
        foreach (int index in trackIndices)
        {
            infoByTrack.TryGetValue(index, out TrackInfoSnapshot? info);
            stagesByTrack.TryGetValue(index, out List<StageTrackMetrics>? stages);
            result.Add(MapTrack(index, info, stages));
        }

        return result;
    }

    private static TrackMetricsResponse MapTrack(
        int trackIndex,
        TrackInfoSnapshot? info,
        List<StageTrackMetrics>? stages)
    {
        List<StageMetricsResponse> stageResponses = (stages ?? [])
            .Select(stage => new StageMetricsResponse
            {
                Stage = DtoMapper.ToSdkMetricsStage(stage.Stage),
                TotalItems = stage.TotalItems,
                TotalBytes = stage.TotalBytes,
                Bitrate = stage.Bitrate,
                AvgDuration = stage.AvgDuration,
                MinDuration = stage.MinDuration,
                MaxDuration = stage.MaxDuration,
                Errors = stage.Errors
            })
            .ToList();

        MediaType mediaType = info?.MediaType ?? default;
        TrackMetricsResponse track = mediaType switch
        {
            MediaType.Video => new VideoTrackMetricsResponse
            {
                Width = info?.Width ?? 0,
                Height = info?.Height ?? 0,
                FrameRate = info?.FrameRate ?? 0
            },
            MediaType.Audio => new AudioTrackMetricsResponse
            {
                SampleRate = info?.SampleRate ?? 0,
                Channels = info?.Channels ?? 0
            },
            _ => new GenericTrackMetricsResponse()
        };

        track.TrackIndex = trackIndex;
        track.MediaType = DtoMapper.ToSdkMediaType(mediaType);
        track.Codec = DtoMapper.ToSdkCodecType(info?.Codec ?? default);
        track.Stages = stageResponses;
        return track;
    }
}
