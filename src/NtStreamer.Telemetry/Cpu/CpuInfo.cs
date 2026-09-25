namespace NtStreamer.Telemetry.Cpu;

/// <summary>
/// Статичная инфа о процессоре, читается один раз на старте. Модель плоская - удобно
/// отдавать в ответ HTTP. Null у поля значит "не удалось достать".
/// </summary>
public sealed record CpuInfo
{
    // Имя модели, например "Intel(R) Core(TM) i5-12600K".
    public string? Name { get; init; }

    // Физические ядра (сумма по сокетам).
    public int PhysicalCores { get; init; }

    // Логические потоки (с учётом Hyper-Threading).
    public int LogicalThreads { get; init; }

    // Максимальная частота, МГц.
    public double? MaxClockMhz { get; init; }
}
