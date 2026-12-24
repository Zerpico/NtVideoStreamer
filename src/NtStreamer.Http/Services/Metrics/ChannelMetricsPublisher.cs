using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Realtime;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Http.Services.Metrics;

/// <summary>Публикует сводку и подробные метрики каналов активным подписчикам.</summary>
internal sealed class ChannelMetricsPublisher : MetricsSubscriptionPublisherBase
{
    private readonly IHubContext<MetricChannelsHub> _hub;
    private readonly IStreamMetricsCatalog _catalog;
    private readonly IChannelService _channels;
    private readonly ILogger<ChannelMetricsPublisher> _logger;

    public ChannelMetricsPublisher(
        ChannelMetricsSubscriptionRegistry subscriptions,
        IHubContext<MetricChannelsHub> hub,
        IStreamMetricsCatalog catalog,
        IChannelService channels,
        ILogger<ChannelMetricsPublisher> logger) : base(subscriptions, logger)
    {
        _hub = hub;
        _catalog = catalog;
        _channels = channels;
        _logger = logger;
    }

    protected override async Task PublishDueAsync(
        IReadOnlyList<MetricsSubscriptionKey> due,
        DateTimeOffset capturedAtUtc,
        CancellationToken cancellationToken)
    {
        ChannelsSummaryResponse? summary = null;
        var details = new Dictionary<(string Channel, bool IncludeSubscribers), ChannelMetricsResponse>();

        foreach (MetricsSubscriptionKey key in due)
        {
            try
            {
                if (key.ChannelPath is null)
                {
                    summary ??= MetricsDtoMapper.ToChannelsSummary(_catalog);
                    await _hub.Clients.Group(key.GroupName)
                        .SendAsync(nameof(IMetricChannelsClient.ChannelsSummaryUpdated), new MetricsUpdate<ChannelsSummaryResponse>
                        {
                            Interval = key.Interval,
                            CapturedAtUtc = capturedAtUtc,
                            Data = summary
                        }, cancellationToken)
                        .ConfigureAwait(false);
                    continue;
                }

                string channelPath = key.ChannelPath;
                ChannelState? configuredChannel = await _channels
                    .GetChannelAsync(channelPath, cancellationToken)
                    .ConfigureAwait(false);
                if (configuredChannel is null)
                {
                    await RemoveChannelGroupAsync(key).ConfigureAwait(false);
                    continue;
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
                    .SendAsync(nameof(IMetricChannelsClient.ChannelDetailUpdated), new ChannelDetailMetricsUpdate
                    {
                        Interval = key.Interval,
                        IncludeSubscribers = key.IncludeSubscribers,
                        CapturedAtUtc = capturedAtUtc,
                        Data = detail
                    }, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to publish channel metrics for '{Channel}'", key.ChannelPath);
            }
        }
    }

    private async Task RemoveChannelGroupAsync(MetricsSubscriptionKey key)
    {
        IReadOnlyList<string> connections = Subscriptions.RemoveGroup(key);
        foreach (string connectionId in connections)
        {
            try
            {
                await _hub.Groups.RemoveFromGroupAsync(connectionId, key.GroupName).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger.LogDebug(exception, "Failed to remove disconnected client from channel metrics group {Group}",
                    key.GroupName);
            }
        }
    }
}
