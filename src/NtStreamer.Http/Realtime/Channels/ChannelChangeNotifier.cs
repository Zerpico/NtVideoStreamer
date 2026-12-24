using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Realtime;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Realtime;

/// <summary>
/// Рассылает изменения каналов всем подключённым клиентам хаба.
/// Ошибка рассылки логируется и не останавливает поток событий.
/// </summary>
public sealed class ChannelChangeNotifier : BackgroundService
{
    private readonly IChannelChangeBus _changes;
    private readonly IChannelService _channels;
    private readonly IHubContext<ChannelsHub> _hub;
    private readonly ILogger<ChannelChangeNotifier> _logger;

    public ChannelChangeNotifier(
        IChannelChangeBus changes,
        IChannelService channels,
        IHubContext<ChannelsHub> hub,
        ILogger<ChannelChangeNotifier> logger)
    {
        _changes = changes;
        _channels = channels;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (ChannelChange change in _changes.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    IReadOnlyList<ChannelChangedEvent> events = await ChannelSnapshotService
                        .CreateEventsAsync(change, _channels, stoppingToken)
                        .ConfigureAwait(false);

                    foreach (ChannelChangedEvent changeEvent in events)
                    {
                        await _hub.Clients.All
                            .SendAsync(nameof(IChannelsClient.ChannelChanged), changeEvent, stoppingToken)
                            .ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to broadcast channel change for '{Path}'", change.Path);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
