using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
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
        var snapshot = collector.GetCurrentSnapshot();
        var result = new SystemMetricsResponse
        {
            CpuUsagePercent = snapshot.CpuUsagePercent,
            WorkingSetBytes = snapshot.WorkingSetBytes,
            GcMemoryBytes = snapshot.GcMemoryBytes,
            ThreadCount = snapshot.ThreadCount,
            GcHeapSizeBytes = snapshot.GcHeapSizeBytes,
            GcAllocatedBytes = snapshot.GcAllocatedBytes,
            Disks = snapshot.Disks.Select(d => new DiskInfoResponse
            {
                Name = d.Name,
                DriveType = d.DriveType,
                TotalBytes = d.TotalBytes,
                FreeBytes = d.FreeBytes
            }).ToList(),
            OsDescription = snapshot.OsDescription,
            Architecture = snapshot.Architecture,
            UptimeSeconds = snapshot.UptimeSeconds
        };
        return Results.Ok(result);
    }
}
