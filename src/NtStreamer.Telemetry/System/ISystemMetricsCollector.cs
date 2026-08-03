namespace NtStreamer.Telemetry;

public interface ISystemMetricsCollector
{
    SystemMetricsSnapshot GetCurrentSnapshot();
}

public class SystemMetricsSnapshot
{
    public double CpuUsagePercent { get; set; }
    public long WorkingSetBytes { get; set; }
    public long GcMemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public long GcHeapSizeBytes { get; set; }
    public long GcAllocatedBytes { get; set; }
    public IReadOnlyList<DiskSnapshot> Disks { get; set; } = Array.Empty<DiskSnapshot>();
    public string OsDescription { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public double UptimeSeconds { get; set; }
}

public class DiskSnapshot
{
    public string Name { get; set; } = string.Empty;
    public string DriveType { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public long FreeBytes { get; set; }
}
