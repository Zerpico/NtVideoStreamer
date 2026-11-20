using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry;

namespace NtStreamer.Http.Controllers;

internal static class SystemMetricsEndpoint
{
    internal static IEndpointRouteBuilder MapSystemMetrics(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var systemMetrics = builder
           .MapGroup("/api/v{version:apiVersion}/system")
           .WithTags("System")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        systemMetrics.MapGet("/metrics", GetSystemMetrics).Produces<SystemMetricsResponse>();
        return builder;
    }

    private static IResult GetSystemMetrics(ISystemMetricsCollector collector)
    {
        return Results.Ok(SystemMetricsDtoMapper.ToResponse(collector));
    }
}
