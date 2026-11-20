using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

public static partial class RealtimeRoutes
{
    public const string MetricSystem = "/hubs/metrics/system";
    public const string MetricChannels = "/hubs/metrics/channels";
}

public static class MetricsRealtimeLimits
{
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromSeconds(60);

    public static void ValidateInterval(TimeSpan? interval)
    {
        if (interval is { } value && (value < MinimumInterval || value > MaximumInterval))
        {
            throw new ArgumentOutOfRangeException(nameof(interval),
                $"Интервал должен быть от {MinimumInterval.TotalSeconds:0} до {MaximumInterval.TotalSeconds:0} секунд.");
        }
    }
}

/// <summary>Коды ошибок вызовов metrics hubs.</summary>
public static class MetricsRealtimeErrorCodes
{
    public const string InvalidSubscription = "invalid_subscription";
    public const string ChannelRequired = "channel_required";
    public const string ChannelNotFound = "channel_not_found";
    public const string InvalidInterval = "invalid_interval";
    public const string SubscriptionLimitExceeded = "subscription_limit_exceeded";
}

/// <summary>Методы system metrics hub, вызываемые клиентом.</summary>
public interface IMetricSystemHub
{
    Task<MetricsSubscriptionAck> Subscribe(SystemMetricsSubscriptionRequest request);
    Task Unsubscribe(Guid subscriptionId);
}

/// <summary>События, которыми system metrics hub отправляет снимки.</summary>
public interface IMetricSystemClient
{
    Task SystemMetricsUpdated(MetricsUpdate<SystemMetricsResponse> update);
}

/// <summary>Методы channel metrics hub, вызываемые клиентом.</summary>
public interface IMetricChannelsHub
{
    Task<MetricsSubscriptionAck> SubscribeSummary(ChannelsSummarySubscriptionRequest request);
    Task<MetricsSubscriptionAck> SubscribeDetail(ChannelDetailSubscriptionRequest request);
    Task Unsubscribe(Guid subscriptionId);
}

/// <summary>События, которыми channel metrics hub отправляет снимки.</summary>
public interface IMetricChannelsClient
{
    Task ChannelsSummaryUpdated(MetricsUpdate<ChannelsSummaryResponse> update);
    Task ChannelDetailUpdated(ChannelDetailMetricsUpdate update);
}
