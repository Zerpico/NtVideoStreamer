using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry;
using TelemetryMetrics = NtStreamer.Telemetry.Channels;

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

    private static IResult GetServerMetrics(IMetricsCollector collector)
    {
        var source = collector.GetServerMetrics();
        var result = new ServerMetricsResponse
        {
            TotalChannels = source.TotalChannels,
            TotalSubscribers = source.TotalSubscribers,
            TotalBitrate = source.TotalBitrate,
            SubscribersByProtocol = source.SubscribersByProtocol.ToDictionary(kvp => DtoMapper.ToSdkStreamTransport(kvp.Key), kvp => kvp.Value),
            Channels = source.Channels.Select(MapChannelMetrics).ToList()
        };
        return Results.Ok(result);
    }

    private static IResult GetChannelMetrics(string path, IMetricsCollector collector)
    {
        var decodedPath = WebUtility.UrlDecode(path);
        var source = collector.GetChannelMetrics(decodedPath);
        if (source == null)
            return Results.NotFound();
        return Results.Ok(MapChannelMetrics(source));
    }

    private static ChannelMetricsResponse MapChannelMetrics(TelemetryMetrics.ChannelMetrics source)
    {
        return new ChannelMetricsResponse
        {
            ChannelPath = source.ChannelPath,
            TotalBitrate = source.TotalBitrate,
            SourceReconnects = source.SourceReconnects,
            SubscribersByProtocol = source.SubscribersByProtocol
                .ToDictionary(kvp => DtoMapper.ToSdkStreamTransport(kvp.Key), kvp => kvp.Value),
            Tracks = source.Tracks.Select(MapTrack).ToList(),
            Subscribers = source.Subscribers.Select(s => new SubscriberMetricsResponse
            {
                SubscriberId = s.SubscriberId,
                Protocol = DtoMapper.ToSdkStreamTransport(s.Protocol),
                RemoteEndPoint = s.RemoteEndPoint,
                ConnectedAt = s.ConnectedAt,
                BytesSent = s.BytesSent,
                BytesReceived = s.BytesReceived,
                DroppedPackets = s.DroppedPackets
            }).ToList()
        };
    }

    private static TrackMetricsResponse MapTrack(TelemetryMetrics.TrackMetrics t)
    {
        var stages = t.Stages.Select(s => new StageMetricsResponse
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

        var mediaType = DtoMapper.ToSdkMediaType(t.MediaType);
        var codec = DtoMapper.ToSdkCodecType(t.Codec);

        TrackMetricsResponse track = t.MediaType switch
        {
            NtStreamer.Core.Models.MediaType.Video => new VideoTrackMetricsResponse
            {
                Width = t.Width,
                Height = t.Height,
                FrameRate = t.FrameRate
            },
            NtStreamer.Core.Models.MediaType.Audio => new AudioTrackMetricsResponse
            {
                SampleRate = t.SampleRate,
                Channels = t.Channels
            },
            _ => new GenericTrackMetricsResponse()
        };

        track.TrackIndex = t.TrackIndex;
        track.MediaType = mediaType;
        track.Codec = codec;
        track.Stages = stages;
        return track;
    }
}
