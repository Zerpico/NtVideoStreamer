using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Telemetry.System;

public class SystemMetricsCollector : ISystemMetricsCollector, IHostedService, IDisposable
{
    private readonly ILogger<SystemMetricsCollector> _logger;
    private readonly TimeSpan _interval;
    private Timer? _timer;
    private readonly Process _process;
    private TimeSpan _lastCpuTime;
    private DateTime _lastCheckTime;
    private volatile SystemMetricsSnapshot _snapshot = new();
    private readonly DateTime _startTime;

    public SystemMetricsCollector(ILogger<SystemMetricsCollector> logger)
    {
        _logger = logger;
        _interval = TimeSpan.FromSeconds(2);
        _process = Process.GetCurrentProcess();
        _lastCpuTime = _process.TotalProcessorTime;
        _lastCheckTime = DateTime.UtcNow;
        _startTime = _process.StartTime.ToUniversalTime();
    }

    public SystemMetricsSnapshot GetCurrentSnapshot() => _snapshot;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        CollectMetrics();
        _timer = new Timer(_ => CollectMetrics(), null, _interval, _interval);
        _logger.LogInformation("SystemMetricsCollector started with interval {Interval}s", _interval.TotalSeconds);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Change(Timeout.Infinite, 0);
        _logger.LogInformation("SystemMetricsCollector stopping");
        return Task.CompletedTask;
    }

    private void CollectMetrics()
    {
        try
        {
            _process.Refresh();

            var now = DateTime.UtcNow;
            var cpuTimeDelta = _process.TotalProcessorTime - _lastCpuTime;
            var wallTimeDelta = now - _lastCheckTime;
            var cpuPercent = wallTimeDelta.TotalMilliseconds > 0
                ? cpuTimeDelta.TotalMilliseconds / (wallTimeDelta.TotalMilliseconds * Environment.ProcessorCount) * 100.0
                : 0.0;
            _lastCpuTime = _process.TotalProcessorTime;
            _lastCheckTime = now;

            var gcInfo = GC.GetGCMemoryInfo();
            var threadCount = ThreadPool.ThreadCount;
            var disks = CollectDiskInfo();

            _snapshot = new SystemMetricsSnapshot
            {
                CpuUsagePercent = Math.Round(cpuPercent, 1),
                WorkingSetBytes = _process.WorkingSet64,
                GcMemoryBytes = GC.GetTotalMemory(false),
                ThreadCount = threadCount,
                GcHeapSizeBytes = gcInfo.HeapSizeBytes,
                GcAllocatedBytes = GC.GetTotalAllocatedBytes(),
                Disks = disks,
                OsDescription = RuntimeInformation.OSDescription,
                Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                UptimeSeconds = (now - _startTime).TotalSeconds
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to collect system metrics");
        }
    }

    private static IReadOnlyList<DiskSnapshot> CollectDiskInfo()
    {
        var result = new List<DiskSnapshot>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                result.Add(new DiskSnapshot
                {
                    Name = drive.Name.TrimEnd(Path.DirectorySeparatorChar),
                    DriveType = drive.DriveType.ToString(),
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.TotalFreeSpace
                });
            }
        }
        catch
        {
        }
        return result;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _process.Dispose();
    }
}
