using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Core.Models.Telemetry;

public enum SubscriberChange
{
    Joined,
    Left
}

/// <summary>
/// Изменение состава подписчиков канала (joined/left). Агрегатор ведёт по ним учёт зрителей
/// </summary>
public readonly struct SubscriberMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
    public required SubscriberChange Change { get; init; }

    /// <summary> Подписчик для <see cref="SubscriberChange.Joined"/>. Может быть группой (мьюксер) </summary>
    public ISubscriberIdentity? Subscriber { get; init; }

    /// <summary> Id подписчика для <see cref="SubscriberChange.Left"/> </summary>
    public string? SubscriberId { get; init; }
}
