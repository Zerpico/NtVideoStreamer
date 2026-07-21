using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Application.Services;

public sealed class StreamingCore : IHostedService, IDisposable
{
    private readonly ChannelRegistryService _channels;
    private readonly ProducerRegistryService _producers;
    private readonly ILogger<StreamingCore> _logger;

    public StreamingCore(
        ChannelRegistryService channels,
        ProducerRegistryService producers,
        ILogger<StreamingCore> logger)
    {
        _channels = channels;
        _producers = producers;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken ct)
    {
        _producers.IsRunning = true;
        _logger.LogInformation("StreamingCore started");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _logger.LogInformation("StreamingCore stopping...");
        await _producers.StopAllAsync(ct).ConfigureAwait(false);
        _channels.Clear();
        _logger.LogInformation("StreamingCore stopped");
    }

    public void Dispose()
    {
        try { StopAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch { /* ignore */ }
    }
}
