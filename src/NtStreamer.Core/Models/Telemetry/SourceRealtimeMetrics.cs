using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

// Типы вводятся заранее, чтобы модель и агрегатор были готовы; эмиссия из RTSP-источника
// подключается отдельным заходом.

/// <summary>
/// Принят один кадр реалтайм-источника (RTSP receive). Аналог SourceReadMetric для сети
/// </summary>
public readonly struct SourceReceiveMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Bytes { get; init; }

    /// <summary Длительность приёма кадра в тиках Stopwatch </summary>
    public required long ReceiveDurationTicks { get; init; }
}

public enum SourceLinkChange
{
    Reconnected,
    Disconnected
}

/// <summary>
/// Соединение реалтайм-источника: переподключение/обрыв. К источнику целиком, поэтому без TrackIndex.
/// </summary>
public readonly struct SourceLinkMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
    public required SourceLinkChange Kind { get; init; }
}

/// <summary>
/// Источник отбросил пакеты из очереди приёма (переполнение). Count - дельта, итог копит агрегатор.
/// </summary>
public readonly struct SourceDropMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required int TrackIndex { get; init; }
    public required long TimestampTicks { get; init; }
    public required int Count { get; init; }
}
