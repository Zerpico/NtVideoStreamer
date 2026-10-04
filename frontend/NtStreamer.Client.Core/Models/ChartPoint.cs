namespace NtStreamer.Client.Core.Models;

/// <summary>
/// Одна точка временного ряда для графиков: числовой X (epoch, мс), значение и имя серии.
/// Серия определяет цвет (см. палитры стадий/движков/сети).
/// </summary>
public sealed class ChartPoint
{
    // Числовой X (epoch, мс) - стабильный идентификатор точки во времени.
    public required long Ts { get; init; }

    // Читаемая метка времени (для тултипа).
    public required string Time { get; init; }

    public required double Value { get; init; }
    public required string Series { get; init; }
}