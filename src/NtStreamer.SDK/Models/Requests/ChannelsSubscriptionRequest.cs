namespace NtStreamer.SDK.Models.Requests;

/// <summary>Подписка на сводку метрик всех каналов.</summary>
public sealed class ChannelsSummarySubscriptionRequest
{
    public required Guid SubscriptionId { get; set; }
    public TimeSpan? Interval { get; set; }
}

/// <summary>Подписка на подробные метрики одного канала.</summary>
public sealed class ChannelDetailSubscriptionRequest
{
    public required Guid SubscriptionId { get; set; }
    public string? ChannelPath { get; set; }
    public TimeSpan? Interval { get; set; }
    public required bool IncludeSubscribers { get; set; }
}
