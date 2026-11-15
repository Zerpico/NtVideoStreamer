namespace NtStreamer.SDK.Models.Responses;

/// <summary>Подробный снимок канала с признаком включённых деталей подписчиков.</summary>
public sealed class ChannelDetailMetricsUpdate
{
    /// <summary>Задан только для initial snapshot; периодические group updates имеют null.</summary>
    public Guid? SubscriptionId { get; set; }
    public TimeSpan Interval { get; set; }
    public bool IncludeSubscribers { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; }
    public ChannelMetricsResponse Data { get; set; } = default!;
}
