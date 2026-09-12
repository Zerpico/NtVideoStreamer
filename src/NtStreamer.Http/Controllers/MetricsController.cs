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
            SubscribersByProtocol = source.SubscribersByProtocol,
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
            SubscribersByProtocol = source.SubscribersByProtocol,
            Tracks = source.Tracks.Select(t => new TrackMetricsResponse
            {
                TrackIndex = t.TrackIndex,
                Codec = DtoMapper.ToSdkCodecType(t.Codec),
                MediaType = DtoMapper.ToSdkMediaType(t.MediaType),
                Bitrate = t.Bitrate,
                TotalBytes = t.TotalBytes,
                TotalPackets = t.TotalPackets
            }).ToList(),
            Subscribers = source.Subscribers.Select(s => new SubscriberMetricsResponse
            {
                SubscriberId = s.SubscriberId,
                Protocol = s.Protocol,
                RemoteEndPoint = s.RemoteEndPoint,
                ConnectedAt = s.ConnectedAt,
                BytesSent = s.BytesSent,
                BytesReceived = s.BytesReceived,
                MediaBytesSent = s.MediaBytesSent,
                MediaPacketsSent = s.MediaPacketsSent,
                DroppedPackets = s.DroppedPackets
            }).ToList()
        };
    }
}
