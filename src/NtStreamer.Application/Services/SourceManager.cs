using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

internal sealed class SourceManager : IHostedService, ISourceManager
{
    private readonly ISourceFactory _factory;
    private readonly ChannelStatusStore _statuses;
    private readonly IProducerRegistry _registry;
    private readonly IOptions<ServerConfig> _serverConfig;
    private readonly ILogger<SourceManager> _logger;

    // HTTP-запросы enable/disable/update приходят параллельно: List здесь давал гонки.
    private readonly object _producersGate = new();
    private readonly Dictionary<string, IMediaProducer> _activeProducers = new(StringComparer.OrdinalIgnoreCase);

    public SourceManager(
        ISourceFactory factory,
        IProducerRegistry registry,
        IOptions<ServerConfig> serverConfig,
        ILogger<SourceManager> logger, ChannelStatusStore statuses)
    {
        _factory = factory;
        _statuses = statuses;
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
                await AttachAsync(src, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to start source '{Path}'", src.Path);
            }
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        IMediaProducer[] snapshot;
        lock (_producersGate)
        {
            snapshot = _activeProducers.Values.ToArray();
            _activeProducers.Clear();
        }

        foreach (var producer in snapshot)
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
    }

    public async Task<IMediaProducer?> AttachAsync(SourceConfig config, CancellationToken ct)
    {
        var run = _statuses.Begin(config.Path);
        IMediaProducer? producer = null;
        try
        {
            producer = await _factory.CreateAsync(config, ct).ConfigureAwait(false);
            await _registry.AttachProducerAsync(producer, ct).ConfigureAwait(false);
            lock (_producersGate)
                _activeProducers[producer.Path] = producer;
            _logger.LogInformation("Source '{Path}' attached", config.Path);
            return producer;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to attach source '{Path}'", config.Path);
            try
            {
                if (producer != null)
                    await producer.DisposeAsync().ConfigureAwait(false);
            }
            catch { }
            ct.ThrowIfCancellationRequested();
            run.Report(new ChannelStatus(ChannelPhase.Stopped, ChannelProblem.From(ex)));
            return null;
        }
    }

    public async Task<bool> DetachAsync(string path, CancellationToken ct)
    {
        _statuses.Forget(path);
        IMediaProducer? producer;
        lock (_producersGate)
            _activeProducers.TryGetValue(path, out producer);

        if (producer == null)
        {
            _logger.LogWarning("No active source found with path '{Path}'", path);
            return true; // останавливать нечего - для вызывающего это успех
        }

        try
        {
            await _registry.DetachProducerAsync(producer, ct).ConfigureAwait(false);

            // Удаляем только свой экземпляр: параллельно путь могли уже пересоздать.
            lock (_producersGate)
            {
                if (_activeProducers.TryGetValue(producer.Path, out var current) &&
                    ReferenceEquals(current, producer))
                {
                    _activeProducers.Remove(producer.Path);
                }
            }

            // Detach отдаёт продьюсера нам обратно и больше о нём не помнит: если его не
            // освободить здесь, ресурсы источника (файл, сокет к камере) переживут выключение
            // канала и могут помешать повторному включению того же пути.
            try
            {
                await producer.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed to dispose source '{Path}'", path); }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to detach source '{Path}'", path);
            return false;
        }
    }
}
