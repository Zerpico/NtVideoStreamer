using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Services;

internal sealed class SourceManager : IHostedService, ISourceManager
{
    private readonly ISourceFactory _factory;
    private readonly IProducerRegistry _registry;
    private readonly IOptions<ServerConfig> _serverConfig;
    private readonly ILogger<SourceManager> _logger;
    private readonly List<IMediaProducer> _activeProducers = [];

    public IReadOnlyList<SourceConfig> Sources => _serverConfig.Value.Sources;

    public SourceManager(
        ISourceFactory factory,
        IProducerRegistry registry,
        IOptions<ServerConfig> serverConfig,
        ILogger<SourceManager> logger)
    {
        _factory = factory;
        _registry = registry;
        _serverConfig = serverConfig;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken ct)
    {
        await AttachAllAsync(ct).ConfigureAwait(false);
    }

    private async Task AttachAllAsync(CancellationToken ct)
    {
        foreach (var src in _serverConfig.Value.Sources)
        {
            if (!src.Enabled)
            {
                _logger.LogInformation("Source '{Path}' is disabled, skipping", src.Path);
                continue;
            }

            try
            {
                var producer = await _factory.CreateAsync(src, ct).ConfigureAwait(false);
                await _registry.AttachProducerAsync(producer, ct).ConfigureAwait(false);
                _activeProducers.Add(producer);
                _logger.LogInformation("Source '{Path}' ({Type}) started", src.Path, src.GetType().Name);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to start source '{Path}'", src.Path);
            }
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        foreach (var producer in _activeProducers)
        {
            try
            {
                await _registry.DetachProducerAsync(producer, ct).ConfigureAwait(false);
                _logger.LogInformation("Source '{Path}' stopped", producer.Path);
                await producer.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to stop source '{Path}'", producer.Path);
            }
        }
        _activeProducers.Clear();
    }

    public async Task<IReadOnlyList<SourceConfig>> StartAllAsync(CancellationToken ct)
    {
        var started = new List<SourceConfig>();
        foreach (var src in _serverConfig.Value.Sources)
        {
            if (!src.Enabled)
                continue;
            try
            {
                var producer = await _factory.CreateAsync(src, ct).ConfigureAwait(false);
                await _registry.AttachProducerAsync(producer, ct).ConfigureAwait(false);
                _activeProducers.Add(producer);
                started.Add(src);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to start source '{Path}'", src.Path);
            }
        }
        return started;
    }

    public async Task<IMediaProducer?> AttachAsync(SourceConfig config, CancellationToken ct)
    {
        var producer = await _factory.CreateAsync(config, ct).ConfigureAwait(false);
        try
        {
            await _registry.AttachProducerAsync(producer, ct).ConfigureAwait(false);
            _activeProducers.Add(producer);
            _logger.LogInformation("Source '{Path}' attached", config.Path);
            return producer;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to attach source '{Path}'", config.Path);
            try
            { await producer.DisposeAsync().ConfigureAwait(false); }
            catch { }
            return null;
        }
    }

    public async Task DetachAsync(string path, CancellationToken ct)
    {
        var producer = _activeProducers.FirstOrDefault(p =>
            p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (producer == null)
        {
            _logger.LogWarning("No active source found with path '{Path}'", path);
            return;
        }

        try
        {
            await _registry.DetachProducerAsync(producer, ct).ConfigureAwait(false);
            _activeProducers.Remove(producer);
            // Detach отдаёт продьюсера нам обратно и больше о нём не помнит: если его не
            // освободить здесь, ресурсы источника (файл, сокет к камере) переживут выключение
            // канала и могут помешать повторному включению того же пути.
            try
            {
                await producer.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed to dispose source '{Path}'", path); }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to detach source '{Path}'", path);
        }
    }
}
