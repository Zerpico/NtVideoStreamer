using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Delivery.Dash;

/// <summary>Периодически останавливает DASH-упаковщики без запросов.</summary>
public sealed class DashCleanupService(
    DashStreamRegistry registry,
    ILogger<DashCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    registry.CleanupIdle(DateTimeOffset.UtcNow);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "DASH idle cleanup failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
