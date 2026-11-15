namespace NtStreamer.SDK.Models.Requests;

/// <summary>Подписка на системные метрики.</summary>
public sealed class SystemMetricsSubscriptionRequest
{
    public Guid SubscriptionId { get; set; }
    public TimeSpan? Interval { get; set; }
}
