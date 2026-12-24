using System.Net;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Errors;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Problems;
using NtStreamer.Telemetry;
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

        metrics.MapGet("/system", GetSystemMetrics).Produces<SystemMetricsResponse>();
        metrics.MapGet("/channels", GetChannelsSummary).Produces<ChannelsSummaryResponse>();
        metrics.MapGet("/channels/{path}", GetChannelMetrics)
            .Produces<ChannelMetricsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return builder;
    }

    private static IResult GetSystemMetrics(ISystemMetricsCollector collector)
    {
        return Results.Ok(SystemMetricsDtoMapper.ToResponse(collector));
    }

    private static IResult GetChannelsSummary(IStreamMetricsCatalog catalog)
    {
        return Results.Ok(MetricsDtoMapper.ToChannelsSummary(catalog));
    }

    private static async Task<IResult> GetChannelMetrics(
        string path,
        bool? includeSubscribers,
        IChannelService channels,
        IStreamMetricsCatalog catalog,
        CancellationToken ct)
    {
        string normalizedPath = SourceConfig.NormalizePath(WebUtility.UrlDecode(path));
        if (normalizedPath.Length == 0)
            return ChannelNotFound(path);

        ChannelState? channel = await channels.GetChannelAsync(normalizedPath, ct);
        if (channel is null)
            return ChannelNotFound(normalizedPath);

        string channelPath = channel.Source.Path;
        if (catalog.TryGetChannel(channelPath) is { } snapshot)
            return Results.Ok(MetricsDtoMapper.ToChannelMetrics(snapshot, catalog, includeSubscribers ?? false));

        return Results.Ok(new ChannelMetricsResponse { ChannelPath = channelPath });
    }

    private static IResult ChannelNotFound(string path) =>
        ApiProblems.Problem(
            StatusCodes.Status404NotFound,
            ApiProblemCodes.ChannelNotFound,
            "Канал не найден",
            $"Канал «{path}» не найден.");
}
