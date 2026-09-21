using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Core.Models;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry.Abstractions;
using NtStreamer.Telemetry.Metrics;

namespace NtStreamer.Http.Controllers;

internal static class MetricsEndpoint
{
    internal static IEndpointRouteBuilder MapMetrics(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var metrics = builder
           .MapGroup("/api/v{version:apiVersion}/metrics")
           .WithTags("Metrics")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        metrics.MapGet("/", GetServerMetrics).Produces<ServerMetricsResponse>();
        metrics.MapGet("/channels/{path}", GetChannelMetrics).Produces<ChannelMetricsResponse>().Produces(404);

        return builder;
    }

    private static IResult GetServerMetrics(IStreamMetricsCatalog catalog)
    {
        var channels = catalog.GetChannels().Select(ch => MapChannel(ch, catalog)).ToList();

        var byProtocol = new Dictionary<SDK.Models.StreamTransport, int>();
        double totalBitrate = 0;
        foreach (var channel in channels)
        {
            totalBitrate += channel.TotalBitrate;
            foreach (var (protocol, count) in channel.SubscribersByProtocol)
                byProtocol[protocol] = byProtocol.GetValueOrDefault(protocol) + count;
        }

        var result = new ServerMetricsResponse
        {
            TotalChannels = channels.Count,
            TotalSubscribers = byProtocol.Values.Sum(),
            TotalBitrate = totalBitrate,
            SubscribersByProtocol = byProtocol,
            Channels = channels
        };
        return Results.Ok(result);
    }

    private static IResult GetChannelMetrics(string path, IStreamMetricsCatalog catalog)
    {
        var decodedPath = WebUtility.UrlDecode(path);
        var channel = catalog.TryGetChannel(decodedPath);
        if (channel == null)
            return Results.NotFound();
        return Results.Ok(MapChannel(channel, catalog));
    }

    private static ChannelMetricsResponse MapChannel(IChannelMetricsSnapshot channel, IStreamMetricsCatalog catalog)
    {
        var subscribers = new List<SubscriberMetricsResponse>();
        var byProtocol = new Dictionary<SDK.Models.StreamTransport, int>();

        foreach (var sub in channel.Subscribers)
        {
            var connection = catalog.TryGetConnection(sub.ConnectionId);
            if (connection == null)
                continue;

            var protocol = DtoMapper.ToSdkStreamTransport(connection.Protocol);
            subscribers.Add(new SubscriberMetricsResponse
            {
                SubscriberId = sub.SubscriberId,
                Protocol = protocol,
                RemoteEndPoint = connection.RemoteEndPoint,
                ConnectedAt = connection.ConnectedAt,
                BytesSent = connection.BytesSent,
                BytesReceived = connection.BytesReceived,
                DroppedPackets = sub.DroppedPackets
            });
            byProtocol[protocol] = byProtocol.GetValueOrDefault(protocol) + 1;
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

    /// <summary>
    /// Собирает треки: метаданные из <c>TrackInfos</c> + разрез по стадиям из <c>Stages</c>,
    /// сгруппированный по индексу трека. Трек может существовать в стадиях без метаданных и наоборот.
    /// </summary>
    private static List<TrackMetricsResponse> MapTracks(IChannelMetricsSnapshot channel)
    {
        var stagesByTrack = channel.Stages
            .GroupBy(s => s.TrackIndex)
            .ToDictionary(g => g.Key, g => g.ToList());

        var infoByTrack = channel.TrackInfos.ToDictionary(i => i.TrackIndex);

        var trackIndices = new SortedSet<int>(infoByTrack.Keys);
        foreach (var idx in stagesByTrack.Keys)
            trackIndices.Add(idx);

        var result = new List<TrackMetricsResponse>(trackIndices.Count);
        foreach (var idx in trackIndices)
        {
            infoByTrack.TryGetValue(idx, out var info);
            stagesByTrack.TryGetValue(idx, out var stages);
            result.Add(MapTrack(idx, info, stages));
        }
        return result;
    }

    private static TrackMetricsResponse MapTrack(int trackIndex, TrackInfoSnapshot? info, List<StageTrackMetrics>? stages)
    {
        var stageResponses = (stages ?? []).Select(s => new StageMetricsResponse
        {
            Stage = DtoMapper.ToSdkMetricsStage(s.Stage),
            TotalItems = s.TotalItems,
            TotalBytes = s.TotalBytes,
            Bitrate = s.Bitrate,
            AvgDuration = s.AvgDuration,
            MinDuration = s.MinDuration,
            MaxDuration = s.MaxDuration,
            Errors = s.Errors
        }).ToList();

        var mediaType = info?.MediaType ?? default;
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
