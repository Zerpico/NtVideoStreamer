using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

// ── Заготовки под реалтайм-источники (RTSP-камера) ────────────────
// Типы вводятся заранее, чтобы модель и агрегатор были готовы; эмиссия из RTSP-источника
// подключается отдельным заходом.

/// <summary>
/// Реалтайм-источник принял один кадр (RTSP receive). Аналог <see cref="SourceReadMetric"/>,
/// но для сетевого приёма: интересны битрейт приёма и время получения.
/// </summary>
public readonly struct SourceReceiveMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }

    /// <summary>Длительность приёма кадра в тиках Stopwatch.</summary>
    public required long ReceiveDurationTicks { get; init; }
}

public enum SourceLinkChange
{
    Reconnected,
    Disconnected
}

/// <summary>
/// Событие соединения реалтайм-источника (переподключение/обрыв). Относится к источнику
/// целиком, поэтому без <c>TrackIndex</c>. Агрегатор копит счётчики.
/// </summary>
public readonly struct SourceLinkMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
    public required SourceLinkChange Kind { get; init; }
}

/// <summary>
/// Реалтайм-источник отбросил пакеты из очереди приёма (переполнение — не успели забрать
/// на транскод/публикацию). Репортёр сообщает дельту <see cref="Count"/> «сейчас выброшено»,
/// нарастающий итог и процент потерь копит агрегатор.
/// </summary>
public readonly struct SourceDropMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Count { get; init; }
}
