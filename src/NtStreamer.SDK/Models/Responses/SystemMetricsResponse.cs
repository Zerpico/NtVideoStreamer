namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Системные метрики, разбитые на логические блоки (ОС, ЦПУ, память, сетевые устройства).
/// </summary>
public class SystemMetricsResponse
{
    public required OsMetricsResponse Os { get; set; }
    public required CpuMetricsResponse Cpu { get; set; }
    public required MemoryMetricsResponse Memory { get; set; }

    /// <summary>Сетевые устройства (интерфейсы).</summary>
    public IReadOnlyList<NetworkMetricsResponse> Network { get; set; } = Array.Empty<NetworkMetricsResponse>();
}

public enum OsType
{
    unknown,
    windows,
    linux,
    macos,
    freebsd
}

public class OsMetricsResponse
{
    public required string Description { get; set; }
    public required OsType Type { get; set; }
    public required string Architecture { get; set; }
    public double UptimeSeconds { get; set; }
}

public class CpuMetricsResponse
{
    public double UsagePercent { get; set; }
    public int ProcessorCount { get; set; }
}

public class MemoryMetricsResponse
{
    public long WorkingSetBytes { get; set; }
    public long GcHeapBytes { get; set; }
    public long GcManagedBytes { get; set; }
    public long GcAllocatedBytes { get; set; }
    public long MachineTotalBytes { get; set; }
    public long MachineUsedBytes { get; set; }
}

public class NetworkMetricsResponse
{
    public required string Name { get; set; }
    public double ReceivedBytesPerSec { get; set; }
    public double SentBytesPerSec { get; set; }

    /// <summary>Основной сетевой адрес интерфейса (не отображается в UI, доступен через API).</summary>
    public string? Ip { get; set; }

    /// <summary>Маска подсети основного адреса.</summary>
    public string? Mask { get; set; }

    /// <summary>Шлюз по умолчанию интерфейса.</summary>
    public string? Gateway { get; set; }
}
