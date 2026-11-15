using Microsoft.Extensions.Hosting;

namespace NtStreamer.Http.Realtime;

/// <summary>Общий cadence и shutdown для publishers метрик одного hub.</summary>
internal abstract class MetricsSubscriptionPublisherBase : BackgroundService
{
    protected MetricsSubscriptionRegistry Subscriptions { get; }

    protected MetricsSubscriptionPublisherBase(MetricsSubscriptionRegistry subscriptions) =>
        Subscriptions = subscriptions;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                IReadOnlyList<MetricsSubscriptionKey> due = Subscriptions.TakeDue(now);
                if (due.Count > 0)
                    await PublishDueAsync(due, now, stoppingToken).ConfigureAwait(false);

                TimeSpan? delay = Subscriptions.GetDelayUntilNextSend(DateTimeOffset.UtcNow);
                await Subscriptions.WaitForChangeAsync(delay, stoppingToken).ConfigureAwait(false);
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
