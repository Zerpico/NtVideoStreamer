namespace NtStreamer.SDK.Models.Responses;

public class SystemMetricsResponse
{
    public double CpuUsagePercent { get; set; }
    public long WorkingSetBytes { get; set; }
    public long GcMemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public long GcHeapSizeBytes { get; set; }
    public long GcAllocatedBytes { get; set; }
    public required string OsDescription { get; set; }
    public required string Architecture { get; set; }
    public double UptimeSeconds { get; set; }
}