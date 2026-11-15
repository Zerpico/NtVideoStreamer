namespace NtStreamer.SDK.Models.Responses;

/// <summary>Подтверждение подписки и фактически используемый интервал обновления.</summary>
public sealed class MetricsSubscriptionAck
{
    public Guid SubscriptionId { get; set; }
    public TimeSpan Interval { get; set; }
}
