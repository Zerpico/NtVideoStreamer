using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Delivery.Hls;

/// <summary>Периодическая остановка неиспользуемых HLS-упаковщиков и TTL-клиентов.</summary>
public sealed class HlsCleanupService(
    HlsStreamRegistry registry,
    ILogger<HlsCleanupService> logger) : BackgroundService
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
                    logger.LogWarning(ex, "HLS idle cleanup failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
