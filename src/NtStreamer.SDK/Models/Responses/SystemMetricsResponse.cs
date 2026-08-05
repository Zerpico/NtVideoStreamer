namespace NtStreamer.SDK.Models.Responses;

public class SystemMetricsResponse
{
    public double CpuUsagePercent { get; set; }
    public long WorkingSetBytes { get; set; }
    public long GcMemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public long GcHeapSizeBytes { get; set; }
    public long GcAllocatedBytes { get; set; }
    public IReadOnlyList<DiskInfoResponse> Disks { get; set; } = Array.Empty<DiskInfoResponse>();
    public required string OsDescription { get; set; }
    public required string Architecture { get; set; }
    public double UptimeSeconds { get; set; }
}

public class DiskInfoResponse
{
    public required string Name { get; set; }
    public required string DriveType { get; set; }
    public long TotalBytes { get; set; }
    public long FreeBytes { get; set; }
}
