using System.Net;
using NtStreamer.Telemetry.Gpu;

namespace NtStreamer.Telemetry;

/// <summary>
/// Снимок системных метрик, разбитый на логические блоки (как разделы диспетчера задач):
/// ОС, загрузка машины, ресурсы процесса, память машины, сетевые устройства, GPU.
/// Данные о машине (<see cref="CpuMetrics"/>, <see cref="MemoryMetrics"/>) и о текущем
/// процессе (<see cref="ProcessMetrics"/>) разделены — это разные вещи и смешивать их нельзя.
/// Все записи неизменяемы — снимок публикуется целиком и читается без блокировок.
/// </summary>
public sealed record SystemMetricsSnapshot
{
    public required OsMetrics Os { get; init; }

    /// <summary>Общая загрузка машины (все процессы), не текущего процесса.</summary>
    public required CpuMetrics Cpu { get; init; }

    /// <summary>Ресурсы текущего процесса: CPU, память, GC, потоки, хендлы.</summary>
    public required ProcessMetrics Process { get; init; }

    /// <summary>Память машины целиком.</summary>
    public required MemoryMetrics Memory { get; init; }

    /// <summary>Сетевые устройства (интерфейсы), по одному на устройство.</summary>
    public required IReadOnlyList<NetworkMetrics> Network { get; init; }

    /// <summary>GPU (их может быть несколько). Пустой список, если сбор недоступен.</summary>
    public required IReadOnlyList<GpuInfo> Gpu { get; init; }
}

/// <summary>Блок «ОС»: описание платформы, версия и архитектура.</summary>
public sealed record OsMetrics
{
    public required string Description { get; init; }

    /// <summary>Версия ОС (например "10.0.22631.0" на Windows, версия ядра на Linux).</summary>
    public string? Version { get; init; }

    public required string Architecture { get; init; }
    public Core.Models.Telemetry.OperatingSystem Type { get; internal set; }
}

/// <summary>Блок «ЦПУ машины»: суммарная загрузка всех ядер и число логических ядер.</summary>
public sealed record CpuMetrics
{
    /// <summary>Загрузка машины, 0..100 (доля от всех логических ядер).</summary>
    public required double UsagePercent { get; init; }

    public required int ProcessorCount { get; init; }
}

/// <summary>Блок «Процесс»: ресурсы, потребляемые текущим процессом.</summary>
public sealed record ProcessMetrics
{
    /// <summary>Загрузка процесса, 0..100 (доля от всех логических ядер).</summary>
    public required double CpuUsagePercent { get; init; }

    /// <summary>Working set процесса (физическая память), байт.</summary>
    public required long WorkingSetBytes { get; init; }

    /// <summary>Выделенная процессу приватная память, байт.</summary>
    public required long PrivateMemoryBytes { get; init; }

    /// <summary>Размер управляемой кучи GC, байт.</summary>
    public required long GcHeapBytes { get; init; }

    /// <summary>Память, занятая управляемыми объектами (<c>GC.GetTotalMemory</c>), байт.</summary>
    public required long GcManagedBytes { get; init; }

    /// <summary>Всего выделено управляемой памяти за время жизни процесса, байт.</summary>
    public required long GcAllocatedBytes { get; init; }

    /// <summary>Число потоков процесса.</summary>
    public required int ThreadCount { get; init; }

    /// <summary>Число открытых хендлов процесса.</summary>
    public required int HandleCount { get; init; }

    /// <summary>Время работы процесса, с.</summary>
    public required double UptimeSeconds { get; init; }
}

/// <summary>Блок «Память машины»: объём, потребление и доступный остаток.</summary>
public sealed record MemoryMetrics
{
    /// <summary>Всего доступной памяти машине/контейнеру, байт.</summary>
    public required long TotalBytes { get; init; }

    /// <summary>Текущая занятая память машины/контейнера, байт.</summary>
    public required long UsedBytes { get; init; }

    /// <summary>Доступная память (Total − Used), байт.</summary>
    public required long AvailableBytes { get; init; }

    /// <summary>Доля использованной памяти машины, 0..100.</summary>
    public required double UsagePercent { get; init; }
}

/// <summary>Блок «Сетевое устройство»: имя интерфейса, текущая скорость приёма/отправки (байт/с),
/// а также сетевой адрес (IP + маска) и шлюз интерфейса.</summary>
public sealed record NetworkMetrics
{
    public required string Name { get; init; }
    public required double ReceivedBytesPerSec { get; init; }
    public required double SentBytesPerSec { get; init; }

    /// <summary>Основной сетевой адрес интерфейса (предпочтительно IPv4; при отсутствии — первый доступный).</summary>
    public IPAddress? Ip { get; init; }

    /// <summary>Маска подсети: для IPv4 — точечная (напр. 255.255.255.0), для IPv6 — длина префикса (напр. /64).</summary>
    public string? Mask { get; init; }

    /// <summary>Шлюз по умолчанию интерфейса (может отсутствовать).</summary>
    public IPAddress? Gateway { get; init; }
}
