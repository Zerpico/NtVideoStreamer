using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry;
using NtStreamer.Telemetry.Gpu;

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
                Version = snapshot.Os.Version,
                Type = snapshot.Os.Type.ToOsType(),
                Architecture = snapshot.Os.Architecture
            },
            Cpu = new CpuMetricsResponse
            {
                UsagePercent = snapshot.Cpu.UsagePercent,
                LogicalThreads = snapshot.Cpu.LogicalThreads,
                Name = snapshot.Cpu.Name,
                PhysicalCores = snapshot.Cpu.PhysicalCores,
                MaxClockMhz = snapshot.Cpu.MaxClockMhz
            },
            Process = new ProcessMetricsResponse
            {
                CpuUsagePercent = snapshot.Process.CpuUsagePercent,
                WorkingSetBytes = snapshot.Process.WorkingSetBytes,
                PrivateMemoryBytes = snapshot.Process.PrivateMemoryBytes,
                GcHeapBytes = snapshot.Process.GcHeapBytes,
                GcManagedBytes = snapshot.Process.GcManagedBytes,
                GcAllocatedBytes = snapshot.Process.GcAllocatedBytes,
                ThreadCount = snapshot.Process.ThreadCount,
                HandleCount = snapshot.Process.HandleCount,
                UptimeSeconds = snapshot.Process.UptimeSeconds
            },
            Memory = new MemoryMetricsResponse
            {
                TotalBytes = snapshot.Memory.TotalBytes,
                UsedBytes = snapshot.Memory.UsedBytes,
                AvailableBytes = snapshot.Memory.AvailableBytes,
                UsagePercent = snapshot.Memory.UsagePercent
            },
            Network = snapshot.Network.Select(n => new NetworkMetricsResponse
            {
                Name = n.Name,
                ReceivedBytesPerSec = n.ReceivedBytesPerSec,
                SentBytesPerSec = n.SentBytesPerSec,
                Ip = n.Ip?.ToString(),
                Mask = n.Mask,
                Gateway = n.Gateway?.ToString()
            }).ToList(),
            Gpu = snapshot.Gpu.Select(MapGpu).ToList()
        };
        return Results.Ok(result);
    }

    private static GpuMetricsResponse MapGpu(GpuInfo gpu) => new()
    {
        Id = gpu.Id,
        Name = gpu.Name,
        Vendor = gpu.Vendor,
        DriverVersion = gpu.DriverVersion,
        SerialNumber = gpu.SerialNumber,
        DedicatedMemoryBytes = (long)gpu.DedicatedMemoryBytes,
        SharedMemoryBytes = (long)gpu.SharedMemoryBytes,
        UsesSharedMemory = gpu.UsesSharedMemory,
        IsSoftwareAdapter = gpu.IsSoftwareAdapter,
        MemoryUsedBytes = gpu.MemoryUsedBytes is { } used ? (long)used : null,
        DedicatedMemoryUsedBytes = gpu.DedicatedMemoryUsedBytes is { } dedUsed ? (long)dedUsed : null,
        SharedMemoryUsedBytes = gpu.SharedMemoryUsedBytes is { } sharedUsed ? (long)sharedUsed : null,
        MemoryBudgetBytes = gpu.MemoryBudgetBytes is { } budget ? (long)budget : null,
        MemoryReservedBytes = gpu.MemoryReservedBytes is { } reserved ? (long)reserved : null,
        MemoryUtilization = gpu.MemoryUtilization,
        Utilization = gpu.Utilization is null
            ? Array.Empty<GpuEngineUsageResponse>()
            : gpu.Utilization
                .Select(kv => new GpuEngineUsageResponse
                {
                    Engine = DtoMapper.ToSdkGpuEngine(kv.Key),
                    Utilization = kv.Value
                })
                .ToList(),
        Status = gpu.Status
    };
}
