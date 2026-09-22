using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

public enum SubscriberChange
{
    Joined,
    Left
}

/// <summary>
/// Событие изменения состава подписчиков канала. Приход/уход подписчика в push-модели —
/// это тоже метрика: агрегатор ведёт по ним учёт зрителей и джойнит с соединениями.
/// </summary>
public readonly struct SubscriberMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
    public required SubscriberChange Change { get; init; }

    /// <summary>Идентичность подписчика для <see cref="SubscriberChange.Joined"/>. Может быть группой (мьюксер).</summary>
    public ISubscriberIdentity? Subscriber { get; init; }

    /// <summary>Идентификатор подписчика для <see cref="SubscriberChange.Left"/>.</summary>
    public string? SubscriberId { get; init; }
}
