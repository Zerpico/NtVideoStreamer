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
        var snapshot = collector.GetCurrentSnapshot();
        var result = new SystemMetricsResponse
        {
            Os = new OsMetricsResponse
            {
                Description = snapshot.Os.Description,
                Type = snapshot.Os.Type.ToOsType(),
                Architecture = snapshot.Os.Architecture,
                UptimeSeconds = snapshot.Os.UptimeSeconds
            },
            Cpu = new CpuMetricsResponse
            {
                UsagePercent = snapshot.Cpu.UsagePercent,
                ProcessorCount = snapshot.Cpu.ProcessorCount
            },
            Memory = new MemoryMetricsResponse
            {
                WorkingSetBytes = snapshot.Memory.WorkingSetBytes,
                GcHeapBytes = snapshot.Memory.GcHeapBytes,
                GcManagedBytes = snapshot.Memory.GcManagedBytes,
                GcAllocatedBytes = snapshot.Memory.GcAllocatedBytes,
                MachineTotalBytes = snapshot.Memory.MachineTotalBytes,
                MachineUsedBytes = snapshot.Memory.MachineUsedBytes
            },
            Network = snapshot.Network.Select(n => new NetworkMetricsResponse
            {
                Name = n.Name,
                ReceivedBytesPerSec = n.ReceivedBytesPerSec,
                SentBytesPerSec = n.SentBytesPerSec,
                Ip = n.Ip?.ToString(),
                Mask = n.Mask,
                Gateway = n.Gateway?.ToString()
            }).ToList()
        };
        return Results.Ok(result);
    }
}
