using System.Net;
using NtStreamer.Telemetry.Gpu;

namespace NtStreamer.Telemetry;

/// <summary>
/// Снимок системных метрик, разбитый на логические блоки (как разделы диспетчера задач):
/// ОС, загрузка машины, ресурсы процесса, память машины, сетевые устройства, GPU.
/// Данные о машине (<see cref="CpuMetrics"/>, <see cref="MemoryMetrics"/>) и о текущем
/// процессе (<see cref="ProcessMetrics"/>) разделены - это разные вещи и смешивать их нельзя.
/// Все записи неизменяемы - снимок публикуется целиком и читается без блокировок.
/// </summary>
public sealed record SystemMetricsSnapshot
{
    public required OsMetrics Os { get; init; }

    /// <summary> Общая загрузка машины (все процессы), не текущего процесса </summary>
    public required CpuMetrics Cpu { get; init; }

    /// <summary> Ресурсы текущего процесса: CPU, память, GC, потоки, хендлы </summary>
    public required ProcessMetrics Process { get; init; }

    /// <summary> Память машины целиком </summary>
    public required MemoryMetrics Memory { get; init; }

    /// <summary> Сетевые интерфейсы, по одному на устройство </summary>
    public required IReadOnlyList<NetworkMetrics> Network { get; init; }

    /// <summary> GPU </summary>
    public required IReadOnlyList<GpuInfo> Gpu { get; init; }
}

/// <summary> ОС, описание платформы, версия и архитектура.</summary>
public sealed record OsMetrics
{
    public required string Description { get; init; }

    // Например "10.0.22631.0" на Windows, версия ядра на Linux.
    public string? Version { get; init; }

    public required string Architecture { get; init; }
    public Core.Models.Telemetry.OperatingSystem Type { get; internal set; }
}

/// <summary>ЦПУ машины: суммарная загрузка всех ядер и статичная инфа о процессоре.</summary>
public sealed record CpuMetrics
{
    public required double UsagePercent { get; init; }

    // Логические потоки (с учётом Hyper-Threading).
    public required int LogicalThreads { get; init; }

    // Имя модели процессора, если удалось достать.
    public string? Name { get; init; }

    // Физические ядра.
    public int PhysicalCores { get; init; }

    // Максимальная частота, МГц.
    public double? MaxClockMhz { get; init; }
}

/// <summary>Процес": ресурсы, потребляемые текущим процессом</summary>
public sealed record ProcessMetrics
{
    /// <summary> Загрузка процесса, 0..100 (доля от всех логических ядер) </summary>
    public required double CpuUsagePercent { get; init; }

    /// <summary> Working set (физическая память) </summary>
    public required long WorkingSetBytes { get; init; }

    /// <summary> Приватная память процесса </summary>
    public required long PrivateMemoryBytes { get; init; }

    /// <summary> Размер управляемой кучи GC </summary>
    public required long GcHeapBytes { get; init; }

    /// <summary> Память под управляемыми объектами (GC.GetTotalMemory) </summary>
    public required long GcManagedBytes { get; init; }

    /// <summary> Всего выделено управляемой памяти за жизнь процесса </summary>
    public required long GcAllocatedBytes { get; init; }

    /// <summary> Число потоков </summary>
    public required int ThreadCount { get; init; }

    /// <summary> Число открытых хендлов </summary>
    public required int HandleCount { get; init; }

    /// <summary> Время работы процесса  </summary>
    public required double UptimeSeconds { get; init; }
}

/// <summary> Память: объём, потребление и доступный остаток </summary>
public sealed record MemoryMetrics
{
    /// <summary> Всего доступной памяти машине/контейнеру, байт </summary>
    public required long TotalBytes { get; init; }

    /// <summary> Занятая память машины/контейнера, байт </summary>
    public required long UsedBytes { get; init; }

    /// <summary> Доступная память (Total - Used), байт </summary>
    public required long AvailableBytes { get; init; }

    /// <summary> Доля использованной памяти, 0..100 </summary>
    public required double UsagePercent { get; init; }
}

/// <summary> Сетевое устройство: имя интерфейса, текущая скорость приёма/отправки (байт/с) </summary>
public sealed record NetworkMetrics
{
    public required string Name { get; init; }
    public required double ReceivedBytesPerSec { get; init; }
    public required double SentBytesPerSec { get; init; }

    /// <summary> Основной адрес интерфейса (предпочтительно IPv4, или первый доступный) </summary>
    public IPAddress? Ip { get; init; }

    /// <summary> Маска подсети </summary>
    public string? Mask { get; init; }

    /// <summary> Шлюз по умолчанию </summary>
    public IPAddress? Gateway { get; init; }
}
