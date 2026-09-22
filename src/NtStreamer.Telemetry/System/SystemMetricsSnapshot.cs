using System.Net;

namespace NtStreamer.Telemetry;

/// <summary>
/// Снимок системных метрик, разбитый на логические блоки (как разделы диспетчера задач):
/// ОС, ЦПУ, память, сетевые устройства. Позже сюда добавится блок GPU (их может быть несколько).
/// Все записи неизменяемы — снимок публикуется целиком и читается без блокировок.
/// </summary>
public sealed record SystemMetricsSnapshot
{
    public required OsMetrics Os { get; init; }
    public required CpuMetrics Cpu { get; init; }
    public required MemoryMetrics Memory { get; init; }

    /// <summary>Сетевые устройства (интерфейсы), по одному на устройство.</summary>
    public required IReadOnlyList<NetworkMetrics> Network { get; init; }
}

/// <summary>Блок «ОС»: описание платформы, архитектура, время работы процесса.</summary>
public sealed record OsMetrics
{
    public required string Description { get; init; }
    public required string Architecture { get; init; }
    public required double UptimeSeconds { get; init; }
    public Core.Models.Telemetry.OperatingSystem Type { get; internal set; }

}

/// <summary>Блок «ЦПУ»: загрузка процесса и число логических ядер.</summary>
public sealed record CpuMetrics
{
    public required double UsagePercent { get; init; }
    public required int ProcessorCount { get; init; }
}

/// <summary>Блок «Память»: процесс (working set), управляемая куча GC и память машины.</summary>
public sealed record MemoryMetrics
{
    public required long WorkingSetBytes { get; init; }
    public required long GcHeapBytes { get; init; }
    public required long GcManagedBytes { get; init; }
    public required long GcAllocatedBytes { get; init; }

    /// <summary>Всего доступной памяти машине/контейнеру.</summary>
    public required long MachineTotalBytes { get; init; }

    /// <summary>Текущая занятая память машины/контейнера.</summary>
    public required long MachineUsedBytes { get; init; }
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
