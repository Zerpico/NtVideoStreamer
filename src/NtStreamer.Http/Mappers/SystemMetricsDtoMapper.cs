using NtStreamer.SDK.Models.Responses;
using NtStreamer.Telemetry;
using NtStreamer.Telemetry.Gpu;

namespace NtStreamer.Http.Mappers;

internal static class SystemMetricsDtoMapper
{
    public static SystemMetricsResponse ToResponse(ISystemMetricsCollector collector)
    {
        SystemMetricsSnapshot snapshot = collector.GetCurrentSnapshot();
        return new SystemMetricsResponse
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
            Network = snapshot.Network.Select(network => new NetworkMetricsResponse
            {
                Name = network.Name,
                ReceivedBytesPerSec = network.ReceivedBytesPerSec,
                SentBytesPerSec = network.SentBytesPerSec,
                Ip = network.Ip?.ToString(),
                Mask = network.Mask,
                Gateway = network.Gateway?.ToString()
            }).ToList(),
            Gpu = snapshot.Gpu.Select(MapGpu).ToList()
        };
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
        DedicatedMemoryUsedBytes = gpu.DedicatedMemoryUsedBytes is { } dedicatedUsed ? (long)dedicatedUsed : null,
        SharedMemoryUsedBytes = gpu.SharedMemoryUsedBytes is { } sharedUsed ? (long)sharedUsed : null,
        MemoryBudgetBytes = gpu.MemoryBudgetBytes is { } budget ? (long)budget : null,
        MemoryReservedBytes = gpu.MemoryReservedBytes is { } reserved ? (long)reserved : null,
        MemoryUtilization = gpu.MemoryUtilization,
        Utilization = gpu.Utilization is null
            ? Array.Empty<GpuEngineUsageResponse>()
            : gpu.Utilization
                .Select(pair => new GpuEngineUsageResponse
                {
                    Engine = EnumDtoMapper.ToSdkGpuEngine(pair.Key),
                    Utilization = pair.Value
                })
                .ToList(),
        Status = gpu.Status
    };
}
