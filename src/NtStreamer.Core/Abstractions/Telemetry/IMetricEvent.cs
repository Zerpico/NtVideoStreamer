namespace NtStreamer.Core.Abstractions.Telemetry;

/// <summary>
/// Стадия конвейера обработки, к которой относится метрика: приём/чтение источником,
/// декодирование, кодирование, публикация каналом. Это плоское измерение (тег), а не
/// иерархия объектов — агрегатор группирует метрики по ключу <c>(channel, track, stage)</c>.
/// </summary>
public enum MetricsStage
{
    Source,
    Decode,
    Encode,
    Channel
}

/// <summary>
/// Общий маркер события телеметрии. Разные факты — это разные реализации с явными полями
/// (у чтения — размер, у декода — длительность), но все они проходят через один приёмник
/// <see cref="IMetricsSink"/> и одну очередь, а разбираются агрегатором по фактическому типу.
/// </summary>
/// <remarks>
/// <para><b>Время.</b> <see cref="TimestampTicks"/> — это отметка монотонного таймера
/// (<see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>) в момент эмиссии, НЕ медиа-PTS и
/// НЕ wall-clock. Все длительности в конкретных событиях — тоже сырые тики Stopwatch (дельта
/// двух вызовов <c>GetTimestamp</c>). Конверсию в <see cref="System.TimeSpan"/> делает
/// агрегатор, репортёр ничего не делит.</para>
/// </remarks>
public interface IMetricEvent
{
    /// <summary>Идентификатор потока (нормализованный путь канала) — ключ склейки метрик.</summary>
    string Channel { get; }

    /// <summary>Момент события в тиках монотонного таймера (Stopwatch) — для оконных расчётов.</summary>
    long TimestampTicks { get; }
}
