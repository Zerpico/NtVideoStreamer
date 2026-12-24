using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry;

namespace NtStreamer.Http.Controllers;

/// <summary>
/// Устаревший endpoint системных метрик. Оставлен для обратной совместимости;
/// используйте <see cref="MetricsEndpoint"/>: <c>GET /api/v{version}/metrics/system</c>.
/// </summary>
[Obsolete("Устаревший endpoint. Используйте GET /api/v{version}/metrics/system.")]
internal static class SystemMetricsEndpoint
{
    internal static IEndpointRouteBuilder MapSystemMetrics(this IEndpointRouteBuilder builder, ApiVersionSet versionSet)
    {
        var systemMetrics = builder
           .MapGroup("/api/v{version:apiVersion}/system")
           .WithTags("System")
           .WithApiVersionSet(versionSet)
           .MapToApiVersion(1);

        systemMetrics.WithMetadata(new ObsoleteAttribute("API v1 /system/metrics устарел; используйте /api/v1/metrics/system."));

        systemMetrics.MapGet("/metrics", GetSystemMetrics).Produces<SystemMetricsResponse>();
        return builder;
    }

    private static IResult GetSystemMetrics(ISystemMetricsCollector collector)
    {
        return Results.Ok(SystemMetricsDtoMapper.ToResponse(collector));
    }
}
