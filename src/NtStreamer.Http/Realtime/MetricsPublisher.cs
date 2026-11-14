using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Http.Realtime;

/// <summary>
/// Отправляет готовые telemetry-снимки только активным группам подписок.
/// Один payload строится один раз для всех групп с одинаковым содержимым.
/// </summary>
public sealed class MetricsPublisher : BackgroundService
{
    private readonly MetricsSubscriptionRegistry _subscriptions;
    private readonly IHubContext<MetricsHub> _hub;
    private readonly IStreamMetricsCatalog _catalog;
    private readonly ISystemMetricsCollector _systemMetrics;
    private readonly IChannelService _channels;
    private readonly ILogger<MetricsPublisher> _logger;

    public MetricsPublisher(
        MetricsSubscriptionRegistry subscriptions,
        IHubContext<MetricsHub> hub,
        IStreamMetricsCatalog catalog,
        ISystemMetricsCollector systemMetrics,
        IChannelService channels,
        ILogger<MetricsPublisher> logger)
    {
        _subscriptions = subscriptions;
        _hub = hub;
        _catalog = catalog;
        _systemMetrics = systemMetrics;
        _channels = channels;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                IReadOnlyList<MetricsSubscriptionKey> due = _subscriptions.TakeDue(now);
                if (due.Count > 0)
                    await PublishDueAsync(due, now, stoppingToken).ConfigureAwait(false);

                TimeSpan? delay = _subscriptions.GetDelayUntilNextSend(DateTimeOffset.UtcNow);
                await _subscriptions.WaitForChangeAsync(delay, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task PublishDueAsync(
        IReadOnlyList<MetricsSubscriptionKey> due,
        DateTimeOffset capturedAtUtc,
        CancellationToken cancellationToken)
    {
        ChannelsSummaryResponse? summary = null;
        SystemMetricsResponse? system = null;
        var details = new Dictionary<(string Channel, bool IncludeSubscribers), ChannelMetricsResponse>();

        foreach (MetricsSubscriptionKey key in due)
        {
            try
            {
                switch (key.Topic)
                {
                    case MetricsTopic.ChannelsSummary:
                        summary ??= MetricsDtoMapper.ToChannelsSummary(_catalog);
                        await _hub.Clients.Group(key.GroupName)
                            .SendAsync(nameof(IMetricsClient.ChannelsSummaryUpdated), new MetricsUpdate<ChannelsSummaryResponse>
                            {
                                Topic = key.Topic,
                                Interval = key.Interval,
                                CapturedAtUtc = capturedAtUtc,
                                Data = summary
                            }, cancellationToken)
                            .ConfigureAwait(false);
                        break;

                    case MetricsTopic.System:
                        system ??= SystemMetricsDtoMapper.ToResponse(_systemMetrics);
                        await _hub.Clients.Group(key.GroupName)
                            .SendAsync(nameof(IMetricsClient.SystemMetricsUpdated), new MetricsUpdate<SystemMetricsResponse>
                            {
                                Topic = key.Topic,
                                Interval = key.Interval,
                                CapturedAtUtc = capturedAtUtc,
                                Data = system
                            }, cancellationToken)
                            .ConfigureAwait(false);
                        break;

                    case MetricsTopic.ChannelDetail when key.ChannelPath is { } channelPath:
                        ChannelState? configuredChannel = await _channels
                            .GetChannelAsync(channelPath, cancellationToken)
                            .ConfigureAwait(false);
                        if (configuredChannel is null)
                        {
                            await RemoveChannelGroupAsync(key).ConfigureAwait(false);
                            break;
                        }

                        var cacheKey = (channelPath, key.IncludeSubscribers);
                        if (!details.TryGetValue(cacheKey, out ChannelMetricsResponse? detail))
                        {
                            detail = _catalog.TryGetChannel(channelPath) is { } snapshot
                                ? MetricsDtoMapper.ToChannelMetrics(snapshot, _catalog, key.IncludeSubscribers)
                                : new ChannelMetricsResponse { ChannelPath = channelPath };
                            details.Add(cacheKey, detail);
                        }

                        await _hub.Clients.Group(key.GroupName)
                            .SendAsync(nameof(IMetricsClient.ChannelDetailUpdated), new MetricsUpdate<ChannelMetricsResponse>
                            {
                                Topic = key.Topic,
                                ChannelPath = channelPath,
                                Interval = key.Interval,
                                IncludeSubscribers = key.IncludeSubscribers,
                                CapturedAtUtc = capturedAtUtc,
                                Data = detail
                            }, cancellationToken)
                            .ConfigureAwait(false);
                        break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish metrics topic {Topic} for channel '{Channel}'",
                    key.Topic, key.ChannelPath);
            }
        }
    }

    private async Task RemoveChannelGroupAsync(MetricsSubscriptionKey key)
    {
        IReadOnlyList<string> connections = _subscriptions.RemoveGroup(key);
        foreach (string connectionId in connections)
        {
            try
            {
                await _hub.Groups.RemoveFromGroupAsync(connectionId, key.GroupName).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to remove disconnected client from metrics group {Group}",
                    key.GroupName);
            }
        }
    }
}
