using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Services.Metrics;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry;

namespace NtStreamer.Http.Realtime;

/// <summary>Только подписки и снимки системных метрик.</summary>
public sealed class MetricSystemHub : Hub, IMetricSystemHub
{
    private readonly ISystemMetricsCollector _systemMetrics;
    private readonly SystemMetricsSubscriptionRegistry _subscriptions;
    private readonly IOptions<RealtimeConfig> _config;

    public MetricSystemHub(
        ISystemMetricsCollector systemMetrics,
        SystemMetricsSubscriptionRegistry subscriptions,
        IOptions<RealtimeConfig> config)
    {
        _systemMetrics = systemMetrics;
        _subscriptions = subscriptions;
        _config = config;
    }

    public Task<MetricsSubscriptionAck> Subscribe(SystemMetricsSubscriptionRequest request)
    {
        if (request is null || request.SubscriptionId == Guid.Empty)
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, "Некорректный запрос подписки на системные метрики.");

        TimeSpan interval = MetricsHubSubscriptionLifecycle.ResolveInterval(request.Interval, _config);
        var key = new MetricsSubscriptionKey(null, interval, IncludeSubscribers: false);
        return MetricsHubSubscriptionLifecycle.SubscribeAsync(
            _subscriptions,
            Groups,
            Context.ConnectionId,
            request.SubscriptionId,
            key,
            () => SendInitialAsync(key, request.SubscriptionId),
            Context.ConnectionAborted);
    }

    public Task Unsubscribe(Guid subscriptionId) =>
        MetricsHubSubscriptionLifecycle.UnsubscribeAsync(
            _subscriptions, Groups, Context.ConnectionId, subscriptionId, Context.ConnectionAborted);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        MetricsHubSubscriptionLifecycle.RemoveConnection(_subscriptions, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    private async Task SendInitialAsync(MetricsSubscriptionKey key, Guid subscriptionId)
    {
        await Clients.Caller.SendAsync(nameof(IMetricSystemClient.SystemMetricsUpdated), new MetricsUpdate<SystemMetricsResponse>
        {
            SubscriptionId = subscriptionId,
            Interval = key.Interval,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Data = SystemMetricsDtoMapper.ToResponse(_systemMetrics)
        }).ConfigureAwait(false);
    }

    private static HubException Reject(string code, string detail) => new($"{code}: {detail}");
}
