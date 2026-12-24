using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Realtime;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.Telemetry;

namespace NtStreamer.Http.Services.Metrics;

/// <summary>Публикует системные метрики только активным группам подписок.</summary>
internal sealed class SystemMetricsPublisher : MetricsSubscriptionPublisherBase
{
    private readonly IHubContext<MetricSystemHub> _hub;
    private readonly ISystemMetricsCollector _systemMetrics;
    private readonly ILogger<SystemMetricsPublisher> _logger;

    public SystemMetricsPublisher(
        SystemMetricsSubscriptionRegistry subscriptions,
        IHubContext<MetricSystemHub> hub,
        ISystemMetricsCollector systemMetrics,
        ILogger<SystemMetricsPublisher> logger) : base(subscriptions, logger)
    {
        _hub = hub;
        _systemMetrics = systemMetrics;
        _logger = logger;
    }

    protected override async Task PublishDueAsync(
        IReadOnlyList<MetricsSubscriptionKey> due,
        DateTimeOffset capturedAtUtc,
        CancellationToken cancellationToken)
    {
        SystemMetricsResponse? snapshot = null;
        foreach (MetricsSubscriptionKey key in due)
        {
            try
            {
                snapshot ??= SystemMetricsDtoMapper.ToResponse(_systemMetrics);
                await _hub.Clients.Group(key.GroupName)
                    .SendAsync(nameof(IMetricSystemClient.SystemMetricsUpdated), new MetricsUpdate<SystemMetricsResponse>
                    {
                        Interval = key.Interval,
                        CapturedAtUtc = capturedAtUtc,
                        Data = snapshot
                    }, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to publish system metrics");
            }
        }
    }
}
