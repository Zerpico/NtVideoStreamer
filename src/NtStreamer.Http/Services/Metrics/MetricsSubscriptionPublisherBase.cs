using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Http.Realtime;

namespace NtStreamer.Http.Services.Metrics;

/// <summary>Общий cadence и shutdown для publishers метрик одного hub.</summary>
internal abstract class MetricsSubscriptionPublisherBase : BackgroundService
{
    private readonly ILogger _logger;

    protected MetricsSubscriptionRegistry Subscriptions { get; }

    protected MetricsSubscriptionPublisherBase(MetricsSubscriptionRegistry subscriptions, ILogger logger)
    {
        Subscriptions = subscriptions;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    DateTimeOffset now = DateTimeOffset.UtcNow;
                    IReadOnlyList<MetricsSubscriptionKey> due = Subscriptions.TakeDue(now);
                    if (due.Count > 0)
                        await PublishDueAsync(due, now, stoppingToken).ConfigureAwait(false);

                    TimeSpan? delay = Subscriptions.GetDelayUntilNextSend(DateTimeOffset.UtcNow);
                    await Subscriptions.WaitForChangeAsync(delay, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Metrics publish iteration failed; continuing");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Subscriptions.Clear();
        }
    }

    protected abstract Task PublishDueAsync(
        IReadOnlyList<MetricsSubscriptionKey> due,
        DateTimeOffset capturedAtUtc,
        CancellationToken cancellationToken);
}
