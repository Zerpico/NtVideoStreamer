using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Services.Metrics;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Http.Realtime;

/// <summary>Сводные и подробные подписки метрик каналов.</summary>
public sealed class MetricChannelsHub : Hub, IMetricChannelsHub
{
    private readonly IStreamMetricsCatalog _catalog;
    private readonly IChannelService _channels;
    private readonly ChannelMetricsSubscriptionRegistry _subscriptions;
    private readonly IOptions<RealtimeConfig> _config;

    public MetricChannelsHub(
        IStreamMetricsCatalog catalog,
        IChannelService channels,
        ChannelMetricsSubscriptionRegistry subscriptions,
        IOptions<RealtimeConfig> config)
    {
        _catalog = catalog;
        _channels = channels;
        _subscriptions = subscriptions;
        _config = config;
    }

    public Task<MetricsSubscriptionAck> SubscribeSummary(ChannelsSummarySubscriptionRequest request)
    {
        if (request is null || request.SubscriptionId == Guid.Empty)
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, "Некорректный запрос сводки метрик каналов.");

        TimeSpan interval = MetricsHubSubscriptionLifecycle.ResolveInterval(request.Interval, _config);
        var key = new MetricsSubscriptionKey(null, interval, IncludeSubscribers: false);
        return SubscribeAsync(request.SubscriptionId, key, id => SendSummaryAsync(key, id));
    }

    public async Task<MetricsSubscriptionAck> SubscribeDetail(ChannelDetailSubscriptionRequest request)
    {
        if (request is null || request.SubscriptionId == Guid.Empty)
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, "Некорректный запрос подробных метрик канала.");
        if (string.IsNullOrWhiteSpace(request.ChannelPath))
            throw Reject(MetricsRealtimeErrorCodes.ChannelRequired, "Для подробных метрик нужно указать путь канала.");

        TimeSpan interval = MetricsHubSubscriptionLifecycle.ResolveInterval(request.Interval, _config);
        string channelPath = NormalizeChannelPath(request.ChannelPath);
        ChannelState? channel = await _channels.GetChannelAsync(channelPath, Context.ConnectionAborted)
            .ConfigureAwait(false);
        if (channel is null)
            throw Reject(MetricsRealtimeErrorCodes.ChannelNotFound, $"Канал '{channelPath}' не найден.");

        // Путь из конфигурации нужен, чтобы варианты регистра различались только один раз.
        channelPath = channel.Source.Path;
        var key = new MetricsSubscriptionKey(channelPath, interval, request.IncludeSubscribers);
        return await SubscribeAsync(request.SubscriptionId, key, id => SendDetailAsync(key, id)).ConfigureAwait(false);
    }

    public Task Unsubscribe(Guid subscriptionId) =>
        MetricsHubSubscriptionLifecycle.UnsubscribeAsync(
            _subscriptions, Groups, Context.ConnectionId, subscriptionId, Context.ConnectionAborted);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        MetricsHubSubscriptionLifecycle.RemoveConnection(_subscriptions, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    internal ChannelMetricsResponse CreateChannelDetail(MetricsSubscriptionKey key)
    {
        if (key.ChannelPath is { } path && _catalog.TryGetChannel(path) is { } snapshot)
            return MetricsDtoMapper.ToChannelMetrics(snapshot, _catalog, key.IncludeSubscribers);

        // Канал может существовать, но пока не иметь накопленных метрик (например, он выключен).
        return new ChannelMetricsResponse { ChannelPath = key.ChannelPath ?? string.Empty };
    }

    private Task<MetricsSubscriptionAck> SubscribeAsync(
        Guid subscriptionId,
        MetricsSubscriptionKey key,
        Func<Guid, Task> sendInitial)
    {
        return MetricsHubSubscriptionLifecycle.SubscribeAsync(
            _subscriptions,
            Groups,
            Context.ConnectionId,
            subscriptionId,
            key,
            () => sendInitial(subscriptionId),
            Context.ConnectionAborted);
    }

    private Task SendSummaryAsync(MetricsSubscriptionKey key, Guid subscriptionId) =>
        Clients.Caller.SendAsync(nameof(IMetricChannelsClient.ChannelsSummaryUpdated), new MetricsUpdate<ChannelsSummaryResponse>
        {
            SubscriptionId = subscriptionId,
            Interval = key.Interval,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Data = MetricsDtoMapper.ToChannelsSummary(_catalog)
        });

    private Task SendDetailAsync(MetricsSubscriptionKey key, Guid subscriptionId) =>
        Clients.Caller.SendAsync(nameof(IMetricChannelsClient.ChannelDetailUpdated), new ChannelDetailMetricsUpdate
        {
            SubscriptionId = subscriptionId,
            Interval = key.Interval,
            IncludeSubscribers = key.IncludeSubscribers,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Data = CreateChannelDetail(key)
        });

    private static string NormalizeChannelPath(string path)
    {
        string normalized = SourceConfig.NormalizePath(path);
        if (normalized.Length == 0)
            throw Reject(MetricsRealtimeErrorCodes.ChannelRequired, "Путь канала не может быть пустым.");
        return normalized;
    }

    private static HubException Reject(string code, string detail) => new($"{code}: {detail}");
}
