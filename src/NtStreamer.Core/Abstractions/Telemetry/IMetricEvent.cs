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
/// Базовый маркер события телеметрии. Несёт только время; ключ склейки (канал или соединение)
/// добавляют специализированные наследники — так у события нет обязательного «канала» там, где
/// его нет (напр. у соединений). Все события проходят через один приёмник <see cref="IMetricsSink"/>
/// и одну очередь, а разбираются агрегатором по фактическому типу.
/// </summary>
/// <remarks>
/// <para><b>Время.</b> <see cref="TimestampTicks"/> — это отметка монотонного таймера
/// (<see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>) в момент эмиссии, НЕ медиа-PTS и
/// НЕ wall-clock. Все длительности в конкретных событиях — тоже сырые тики Stopwatch (дельта
/// двух вызовов <c>GetTimestamp</c>). Конверсию в <see cref="System.TimeSpan"/> делает
/// агрегатор, репортёр ничего не делит.</para>
/// <para><b>Расширение.</b> Новая ось метрик = новый наследник <see cref="IMetricEvent"/>
/// (как <see cref="IChannelMetricEvent"/>/<see cref="IConnectionMetricEvent"/>); приёмник и
/// очередь при этом не меняются.</para>
/// </remarks>
public interface IMetricEvent
{
    /// <summary>Момент события в тиках монотонного таймера (Stopwatch) — для оконных расчётов.</summary>
    long TimestampTicks { get; }
}

/// <summary>
/// Событие метрик, привязанное к каналу (стадии source/decode/encode/channel). Ключ склейки —
/// путь канала; трек-специфичные события дополнительно несут индекс трека своими полями.
/// </summary>
public interface IChannelMetricEvent : IMetricEvent
{
    /// <summary>Идентификатор потока (нормализованный путь канала) — ключ склейки метрик канала.</summary>
    string Channel { get; }
}

/// <summary>
/// Событие метрик, привязанное к сетевому соединению подписчика (RTSP-сессия, MSE-клиент).
/// Ключ склейки — идентификатор соединения; связь с подписчиком/каналом — через
/// <c>ISubscriberIdentity.ConnectionId</c> при чтении.
/// </summary>
public interface IConnectionMetricEvent : IMetricEvent
{
    /// <summary>Идентификатор соединения — ключ склейки метрик соединения.</summary>
    string ConnectionId { get; }
}
