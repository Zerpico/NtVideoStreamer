namespace NtStreamer.SDK.Models.Responses;

/// <summary>Периодический снимок метрик одного типа.</summary>
public sealed class MetricsUpdate<T>
{
    /// <summary>Задан только для initial snapshot; периодические group updates имеют null.</summary>
    public Guid? SubscriptionId { get; set; }
    public TimeSpan Interval { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; }
    public T Data { get; set; } = default!;
}
