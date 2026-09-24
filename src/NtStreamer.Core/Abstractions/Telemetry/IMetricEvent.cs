namespace NtStreamer.Core.Abstractions.Telemetry;

/// <summary>
/// Стадия конвейера: source/decode/encode/channel. 
/// Плоский тег, агрегатор группирует по (channel, track, stage).
/// </summary>
public enum MetricsStage
{
    Source,
    Decode,
    Encode,
    Channel
}

/// <summary>
/// Базовый маркер события телеметрии. Несёт только время; ключ склейки (канал/соединение)
/// добавляют наследники, поэтому обязательного "канала" нигде нет. TimestampTicks - тики
/// монотонного Stopwatch, не медиа-PTS и не wall-clock. Длительности событий - тоже тики,
/// в TimeSpan их переводит агрегатор
/// </summary>
public interface IMetricEvent
{
    /// <summary> Момент события в тиках Stopwatch (для оконных расчётов) </summary>
    long TimestampTicks { get; }
}

/// <summary>
/// Событие метрик канала (стадии source/decode/encode/channel). Ключ склейки - путь канала.
/// </summary>
public interface IChannelMetricEvent : IMetricEvent
{
    /// <summary> Идентификатор потока (нормализованный путь канала) </summary>
    string Channel { get; }
}

/// <summary>
/// Событие метрик соединения подписчика (RTSP-сессия, MSE-клиент). Ключ склейки - ConnectionId.
/// </summary>
public interface IConnectionMetricEvent : IMetricEvent
{
    /// <summary> Идентификатор соединения </summary>
    string ConnectionId { get; }
}
