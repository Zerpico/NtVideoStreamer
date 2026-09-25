namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Системные метрики по блокам: ОС, загрузка машины, ресурсы процесса, память, сеть, GPU.
/// Данные машины и текущего процесса разделены.
/// </summary>
public class SystemMetricsResponse
{
    public required OsMetricsResponse Os { get; set; }

    /// <summary> Общая загрузка машины (все процессы) </summary>
    public required CpuMetricsResponse Cpu { get; set; }

    /// <summary> Ресурсы текущего процесса: CPU, память, GC, потоки, хендлы </summary>
    public required ProcessMetricsResponse Process { get; set; }

    /// <summary> Память машины целиком </summary>
    public required MemoryMetricsResponse Memory { get; set; }

    /// <summary> Сетевые устройства (интерфейсы) </summary>
    public IReadOnlyList<NetworkMetricsResponse> Network { get; set; } = [];

    /// <summary> GPU (их может быть несколько) </summary>
    public IReadOnlyList<GpuMetricsResponse> Gpu { get; set; } = [];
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

    /// <summary> Версия ОС; на Windows - "10.0.XXXXX.0", на Linux - версия ядра </summary>
    public string? Version { get; set; }

    public required OsType Type { get; set; }
    public required string Architecture { get; set; }
}

/// <summary>Загрузка CPU машины и статичная инфа о процессоре.</summary>
public class CpuMetricsResponse
{
    public double UsagePercent { get; set; }

    // Логические потоки (с учётом Hyper-Threading).
    public int LogicalThreads { get; set; }

    // Имя модели процессора; null, если не удалось достать.
    public string? Name { get; set; }

    // Физические ядра.
    public int PhysicalCores { get; set; }

    // Максимальная частота, МГц.
    public double? MaxClockMhz { get; set; }
}

/// <summary>Ресурсы текущего процесса.</summary>
public class ProcessMetricsResponse
{
    /// <summary> Загрузка процесса, 0..100 (доля от всех логических ядер) </summary>
    public double CpuUsagePercent { get; set; }

    public long WorkingSetBytes { get; set; }
    public long PrivateMemoryBytes { get; set; }
    public long GcHeapBytes { get; set; }
    public long GcManagedBytes { get; set; }
    public long GcAllocatedBytes { get; set; }
    public int ThreadCount { get; set; }
    public int HandleCount { get; set; }

    /// <summary> Время работы процесса </summary>
    public double UptimeSeconds { get; set; }
}

/// <summary>Память машины.</summary>
public class MemoryMetricsResponse
{
    public long TotalBytes { get; set; }
    public long UsedBytes { get; set; }
    public long AvailableBytes { get; set; }

    /// <summary> Доля использованной памяти, 0..100 </summary>
    public double UsagePercent { get; set; }
}

public class NetworkMetricsResponse
{
    public required string Name { get; set; }
    public double ReceivedBytesPerSec { get; set; }
    public double SentBytesPerSec { get; set; }

    /// <summary> Основной сетевой адрес интерфейса </summary>
    public string? Ip { get; set; }

    /// <summary> Маска подсети основного адреса </summary>
    public string? Mask { get; set; }

    /// <summary> Шлюз по умолчанию интерфейса </summary>
    public string? Gateway { get; set; }
}

/// <summary>Логический движок GPU.</summary>
public enum GpuEngine
{
    general,
    encode,
    decode,
    copy,
    compute,
    video_processing
}

/// <summary>Нагрузка GPU по одному движку, доля 0..1.</summary>
public class GpuEngineUsageResponse
{
    public GpuEngine Engine { get; set; }
    public double Utilization { get; set; }
}

/// <summary>Один GPU: статика (имя, объём памяти) и динамика (нагрузка, потребление)</summary>
public class GpuMetricsResponse
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string Vendor { get; set; }
    public string? DriverVersion { get; set; }
    public string? SerialNumber { get; set; }

    public long DedicatedMemoryBytes { get; set; }
    public long SharedMemoryBytes { get; set; }
    public bool UsesSharedMemory { get; set; }
    public bool IsSoftwareAdapter { get; set; }

    public long? MemoryUsedBytes { get; set; }
    public long? DedicatedMemoryUsedBytes { get; set; }
    public long? SharedMemoryUsedBytes { get; set; }
    public long? MemoryBudgetBytes { get; set; }
    public long? MemoryReservedBytes { get; set; }

    /// <summary Доля использованной памяти, 0..1 </summary>
    public double? MemoryUtilization { get; set; }

    /// <summary Нагрузка по движкам, доля 0..1 на каждый доступный движок </summary>
    public IReadOnlyList<GpuEngineUsageResponse> Utilization { get; set; } = [];

    /// <summary Состояние карты: "ok" / "degraded" / "failed" </summary>
    public string? Status { get; set; }
}
