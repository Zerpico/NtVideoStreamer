using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

public static partial class RealtimeRoutes
{
    public const string Metrics = "/hubs/metrics";
}

/// <summary>Вид метрик, на который подписывается клиент.</summary>
public enum MetricsTopic
{
    ChannelsSummary,
    System,
    ChannelDetail
}

public static class MetricsRealtimeLimits
{
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromSeconds(60);
}

/// <summary>Ошибка запроса подписки на метрики.</summary>
public static class MetricsRealtimeErrorCodes
{
    public const string InvalidSubscription = "invalid_subscription";
    public const string ChannelRequired = "channel_required";
    public const string ChannelNotAllowed = "channel_not_allowed";
    public const string ChannelNotFound = "channel_not_found";
    public const string InvalidInterval = "invalid_interval";
    public const string SubscriptionLimitExceeded = "subscription_limit_exceeded";
}

/// <summary>
/// Одна подписка на метрики. Interval равен null, если используется серверное значение по умолчанию.
/// ChannelPath обязателен только для ChannelDetail. IncludeSubscribers действует только для ChannelDetail.
/// </summary>
public sealed class MetricsSubscriptionRequest
{
    public Guid SubscriptionId { get; set; }
    public MetricsTopic Topic { get; set; }
    public string? ChannelPath { get; set; }
    public TimeSpan? Interval { get; set; }
    public bool IncludeSubscribers { get; set; }
}

/// <summary>Принятая сервером подписка и реально используемый период обновления.</summary>
public sealed class MetricsSubscriptionAck
{
    public Guid SubscriptionId { get; set; }
    public TimeSpan Interval { get; set; }
}

/// <summary>Снимок метрик с контекстом подписки и временем его формирования.</summary>
public sealed class MetricsUpdate<T>
{
    public MetricsTopic Topic { get; set; }
    public string? ChannelPath { get; set; }
    public TimeSpan Interval { get; set; }
    public bool IncludeSubscribers { get; set; }
    public DateTimeOffset CapturedAtUtc { get; set; }
    public T Data { get; set; } = default!;
}

/// <summary>Компактная сводка метрик каналов; подробные стадии доступны в ChannelDetail.</summary>
public sealed class ChannelsSummaryResponse
{
    public int TotalChannels { get; set; }
    public int TotalSubscribers { get; set; }
    public double TotalBitrate { get; set; }
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
    public IReadOnlyList<ChannelMetricsSummaryResponse> Channels { get; set; } = Array.Empty<ChannelMetricsSummaryResponse>();
}

/// <summary>Лёгкие метрики одного канала для ChannelsSummary.</summary>
public sealed class ChannelMetricsSummaryResponse
{
    public string ChannelPath { get; set; } = string.Empty;
    public double TotalBitrate { get; set; }
    public long SourceReconnects { get; set; }
    public int SubscriberCount { get; set; }
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
}

/// <summary>Методы хаба метрик, вызываемые клиентом.</summary>
public interface IMetricsHub
{
    Task<MetricsSubscriptionAck> Subscribe(MetricsSubscriptionRequest request);
    Task Unsubscribe(Guid subscriptionId);
}

/// <summary>Методы, которыми сервер отправляет метрики клиенту.</summary>
public interface IMetricsClient
{
    Task ChannelsSummaryUpdated(MetricsUpdate<ChannelsSummaryResponse> update);
    Task SystemMetricsUpdated(MetricsUpdate<SystemMetricsResponse> update);
    Task ChannelDetailUpdated(MetricsUpdate<ChannelMetricsResponse> update);
}
