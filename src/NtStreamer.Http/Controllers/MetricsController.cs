using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Application.Services;
using NtStreamer.Telemetry.Channels;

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

        metrics.MapGet("/", GetServerMetrics).Produces<ServerMetrics>();
        metrics.MapGet("/channels/{path}", GetChannelMetrics).Produces<ChannelMetrics>().Produces(404);

        return builder;
    }

    private static IResult GetServerMetrics(MetricsCollector collector)
    {
        var metrics = collector.GetServerMetrics();
        return Results.Ok(metrics);
    }

    private static IResult GetChannelMetrics(string path, MetricsCollector collector)
    {
        var decodedPath = WebUtility.UrlDecode(path);
        var metrics = collector.GetChannelMetrics(decodedPath);
        if (metrics == null)
            return Results.NotFound();
        return Results.Ok(metrics);
    }
}
