using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry.Abstractions;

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
        return Results.Ok(MetricsDtoMapper.ToServerMetrics(catalog));
    }

    private static IResult GetChannelMetrics(string path, IStreamMetricsCatalog catalog)
    {
        string decodedPath = WebUtility.UrlDecode(path);
        IChannelMetricsSnapshot? channel = catalog.TryGetChannel(decodedPath);
        if (channel is null)
            return Results.NotFound();

        return Results.Ok(MetricsDtoMapper.ToChannelMetrics(channel, catalog));
    }
}
