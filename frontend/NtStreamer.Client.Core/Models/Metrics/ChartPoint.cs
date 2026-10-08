namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>
/// Одна точка временного ряда для графиков: числовой X (epoch, мс), значение и имя серии
/// </summary>
public sealed class ChartPoint
{
    // Числовой X (epoch, мс) - стабильный идентификатор точки во времени.
    public required long Ts { get; init; }

    public required double Value { get; init; }
    public required string Series { get; init; }
}
