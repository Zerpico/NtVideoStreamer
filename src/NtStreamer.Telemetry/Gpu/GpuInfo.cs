namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Один GPU. Статические поля заполняются при Discover и больше не меняются,
/// динамические обновляются каждый тик. Null у динамического поля значит "недоступно".
/// Модель плоская, чтобы удобно отображаться в ответ HTTP.
/// </summary>
public sealed record GpuInfo
{
    // Статика (снапшот железа).

    /// <summary>Стабильный идентификатор карты (LUID на Windows, PCI BDF на Linux).</summary>
    public required string Id { get; init; }

    /// <summary>Имя модели, например "NVIDIA GeForce RTX 3050".</summary>
    public required string Name { get; init; }

    /// <summary>Имя вендора, например "NVIDIA".</summary>
    public required string Vendor { get; init; }

    /// <summary>Версия драйвера.</summary>
    public string? DriverVersion { get; init; }

    /// <summary>Серийный номер. Best-effort: часто недоступен.</summary>
    public string? SerialNumber { get; init; }

    /// <summary>Выделенная видеопамять адаптера, байт. У дискретных карт это реальный объём VRAM.</summary>
    public ulong DedicatedMemoryBytes { get; init; }

    /// <summary>
    /// Доступная адаптеру разделяемая память из ОЗУ, байт. У встроенной графики это
    /// основной объём памяти, у дискретной лишь дополнительный, поэтому сравнивать
    /// её с объёмом VRAM нельзя.
    /// </summary>
    public ulong SharedMemoryBytes { get; init; }

    /// <summary>
    /// Память адаптера общая с ОЗУ (встроенная графика). Если true, основной объём это
    /// <see cref="SharedMemoryBytes"/>, а не <see cref="DedicatedMemoryBytes"/>.
    /// </summary>
    public bool UsesSharedMemory { get; init; }

    /// <summary>Программный адаптер (WARP, mirror-драйвер и т.п.).</summary>
    public bool IsSoftwareAdapter { get; init; }

    // Динамика (снапшот нагрузок).

    /// <summary>
    /// Основное потребление памяти: выделенная VRAM, а для адаптеров с общей памятью
    /// разделяемая. Null значит данных нет.
    /// </summary>
    public ulong? MemoryUsedBytes { get; init; }

    /// <summary>Использовано выделенной видеопамяти, байт.</summary>
    public ulong? DedicatedMemoryUsedBytes { get; init; }

    /// <summary>Использовано разделяемой памяти, байт.</summary>
    public ulong? SharedMemoryUsedBytes { get; init; }

    /// <summary>Бюджет видеопамяти для процесса, байт.</summary>
    public ulong? MemoryBudgetBytes { get; init; }

    /// <summary>Зарезервировано видеопамяти, байт.</summary>
    public ulong? MemoryReservedBytes { get; init; }

    /// <summary>Доля использованной памяти, 0..1.</summary>
    public double? MemoryUtilization { get; init; }

    /// <summary>Нагрузка по движкам, доля 0..1 на каждый доступный движок.</summary>
    public IReadOnlyDictionary<GpuEngine, double>? Utilization { get; init; }

    /// <summary>Состояние карты: "ok" / "degraded" / "failed".</summary>
    public string? Status { get; init; }
}
