using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Http.Realtime;

/// <summary>Клиентские подписки на готовые снимки метрик.</summary>
public sealed class MetricsHub : Hub, IMetricsHub
{
    private readonly IStreamMetricsCatalog _catalog;
    private readonly ISystemMetricsCollector _systemMetrics;
    private readonly IChannelService _channels;
    private readonly MetricsSubscriptionRegistry _subscriptions;
    private readonly IOptions<RealtimeConfig> _config;

    public MetricsHub(
        IStreamMetricsCatalog catalog,
        ISystemMetricsCollector systemMetrics,
        IChannelService channels,
        MetricsSubscriptionRegistry subscriptions,
        IOptions<RealtimeConfig> config)
    {
        _catalog = catalog;
        _systemMetrics = systemMetrics;
        _channels = channels;
        _subscriptions = subscriptions;
        _config = config;
    }

    public async Task<MetricsSubscriptionAck> Subscribe(MetricsSubscriptionRequest request)
    {
        if (request is null || request.SubscriptionId == Guid.Empty || !Enum.IsDefined(request.Topic))
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, "Некорректный запрос подписки на метрики.");

        TimeSpan interval;
        try
        {
            interval = MetricsSubscriptionPolicy.ResolveInterval(request.Interval, _config.Value.MetricsDefaultInterval);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw Reject(MetricsRealtimeErrorCodes.InvalidInterval,
                $"Интервал должен быть от {MetricsRealtimeLimits.MinimumInterval.TotalSeconds:0} до {MetricsRealtimeLimits.MaximumInterval.TotalSeconds:0} секунд.");
        }

        bool includeSubscribers = request.IncludeSubscribers;
        string? channelPath = null;

        if (includeSubscribers && request.Topic != MetricsTopic.ChannelDetail)
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription,
                "Детали подписчиков доступны только в подписке ChannelDetail.");

        if (request.Topic == MetricsTopic.ChannelDetail)
        {
            if (string.IsNullOrWhiteSpace(request.ChannelPath))
                throw Reject(MetricsRealtimeErrorCodes.ChannelRequired,
                    "Для ChannelDetail нужно указать путь канала.");

            channelPath = NormalizeChannelPath(request.ChannelPath);

            ChannelState? channel = await _channels.GetChannelAsync(channelPath, Context.ConnectionAborted)
                .ConfigureAwait(false);
            if (channel is null)
                throw Reject(MetricsRealtimeErrorCodes.ChannelNotFound, $"Канал '{channelPath}' не найден.");

            // Channel paths are case-insensitive in the registry; use the configured spelling so
            // clients that differ only by path casing share the same metrics group.
            channelPath = channel.Source.Path;
        }
        else if (request.ChannelPath is not null)
        {
            throw Reject(MetricsRealtimeErrorCodes.ChannelNotAllowed,
                "Для ChannelsSummary и System путь канала указывать нельзя.");
        }

        var key = new MetricsSubscriptionKey(request.Topic, channelPath, interval, includeSubscribers);
        MetricsSubscriptionRegistry.Registration registration;
        try
        {
            registration = _subscriptions.Register(Context.ConnectionId, request, key);
        }
        catch (MetricsSubscriptionLimitException)
        {
            throw Reject(MetricsRealtimeErrorCodes.SubscriptionLimitExceeded,
                "Достигнут лимит подписок на одном соединении.");
        }
        catch (InvalidOperationException ex)
        {
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, ex.Message);
        }

        try
        {
            if (registration.AddConnectionToGroup)
                await Groups.AddToGroupAsync(Context.ConnectionId, key.GroupName, Context.ConnectionAborted)
                    .ConfigureAwait(false);

            await SendInitialAsync(key).ConfigureAwait(false);
        }
        catch
        {
            if (!registration.IsDuplicate)
            {
                MetricsSubscriptionRegistry.Removal removal =
                    _subscriptions.Remove(Context.ConnectionId, request.SubscriptionId);
                if (removal.RemoveConnectionFromGroup)
                {
                    try
                    {
                        await Groups.RemoveFromGroupAsync(Context.ConnectionId, removal.Key.GroupName)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        // Соединение может уже быть закрыто.
                    }
                }
            }

            throw;
        }

        return new MetricsSubscriptionAck
        {
            SubscriptionId = request.SubscriptionId,
            Interval = interval
        };
    }

    public async Task Unsubscribe(Guid subscriptionId)
    {
        MetricsSubscriptionRegistry.Removal removal =
            _subscriptions.Remove(Context.ConnectionId, subscriptionId);
        if (removal.RemoveConnectionFromGroup)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, removal.Key.GroupName, Context.ConnectionAborted)
                .ConfigureAwait(false);
        }
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _subscriptions.RemoveConnection(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    internal async Task SendInitialAsync(MetricsSubscriptionKey key)
    {
        DateTimeOffset capturedAt = DateTimeOffset.UtcNow;
        switch (key.Topic)
        {
            case MetricsTopic.ChannelsSummary:
                await Clients.Caller.SendAsync(nameof(IMetricsClient.ChannelsSummaryUpdated), new MetricsUpdate<ChannelsSummaryResponse>
                {
                    Topic = key.Topic,
                    Interval = key.Interval,
                    CapturedAtUtc = capturedAt,
                    Data = MetricsDtoMapper.ToChannelsSummary(_catalog)
                }).ConfigureAwait(false);
                break;

            case MetricsTopic.System:
                await Clients.Caller.SendAsync(nameof(IMetricsClient.SystemMetricsUpdated), new MetricsUpdate<SDK.Models.Responses.SystemMetricsResponse>
                {
                    Topic = key.Topic,
                    Interval = key.Interval,
                    CapturedAtUtc = capturedAt,
                    Data = SystemMetricsDtoMapper.ToResponse(_systemMetrics)
                }).ConfigureAwait(false);
                break;

            case MetricsTopic.ChannelDetail:
                await Clients.Caller.SendAsync(nameof(IMetricsClient.ChannelDetailUpdated), new MetricsUpdate<SDK.Models.Responses.ChannelMetricsResponse>
                {
                    Topic = key.Topic,
                    ChannelPath = key.ChannelPath,
                    Interval = key.Interval,
                    IncludeSubscribers = key.IncludeSubscribers,
                    CapturedAtUtc = capturedAt,
                    Data = CreateChannelDetail(key)
                }).ConfigureAwait(false);
                break;

            default:
                throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, "Неизвестный тип метрик.");
        }
    }

    internal SDK.Models.Responses.ChannelMetricsResponse CreateChannelDetail(MetricsSubscriptionKey key)
    {
        if (key.ChannelPath is { } path && _catalog.TryGetChannel(path) is { } snapshot)
            return MetricsDtoMapper.ToChannelMetrics(snapshot, _catalog, key.IncludeSubscribers);

        // Канал может существовать, но пока не иметь накопленных метрик (например, он выключен).
        return new SDK.Models.Responses.ChannelMetricsResponse
        {
            ChannelPath = key.ChannelPath ?? string.Empty
        };
    }

    private static string NormalizeChannelPath(string path)
    {
        string normalized = NtStreamer.Core.Configuration.SourceConfig.NormalizePath(path);
        if (normalized.Length == 0)
            throw Reject(MetricsRealtimeErrorCodes.ChannelRequired, "Путь канала не может быть пустым.");

        return normalized;
    }

    private static HubException Reject(string code, string detail) => new($"{code}: {detail}");
}
