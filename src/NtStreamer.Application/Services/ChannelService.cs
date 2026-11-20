using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Configuration;
using NtStreamer.Application.Realtime;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Services;

internal sealed class ChannelService : IChannelService
{
    private readonly ISourceManager _sourceManager;
    private readonly IChannelRegistry _channelRegistry;
    private readonly IAppConfigurationProvider<ServerConfig> _configProvider;
    private readonly IChannelChangeBus _changes;
    private readonly ILogger<ChannelService> _logger;

    // Все изменения Sources - read-modify-write: без сериализации два параллельных
    // enable/disable/update теряют изменения друг друга.
    private readonly SemaphoreSlim _mutations = new(1, 1);

    public ChannelService(
        ISourceManager sourceManager,
        IChannelRegistry channelRegistry,
        IAppConfigurationProvider<ServerConfig> configProvider,
        IChannelChangeBus changes,
        ILogger<ChannelService> logger)
    {
        _sourceManager = sourceManager;
        _channelRegistry = channelRegistry;
        _configProvider = configProvider;
        _changes = changes;
        _logger = logger;
    }

    public Task<IReadOnlyList<ChannelState>> GetAllChannelsAsync(CancellationToken ct)
    {
        var sources = _configProvider.Current.Sources;
        var result = new List<ChannelState>(sources.Count);

        foreach (var source in sources)
        {
            var channel = _channelRegistry.TryGetChannel(source.Path);
            result.Add(new ChannelState(source, channel));
        }

        return Task.FromResult<IReadOnlyList<ChannelState>>(result);
    }

    public Task<ChannelState?> GetChannelAsync(string path, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        var source = FindSource(normalizedPath);

        if (source == null)
            return Task.FromResult<ChannelState?>(null);

        var channel = _channelRegistry.TryGetChannel(normalizedPath);
        return Task.FromResult<ChannelState?>(new ChannelState(source, channel));
    }

    public Task<bool> EnableAsync(string path, CancellationToken ct) =>
        MutateAsync(() => EnableCoreAsync(path, ct), ct);

    public Task<bool> DisableAsync(string path, CancellationToken ct) =>
        MutateAsync(() => DisableCoreAsync(path, ct), ct);

    public Task<ChannelState?> AddSourceAsync(SourceConfig config, CancellationToken ct) =>
        MutateAsync(() => AddSourceCoreAsync(config, ct), ct);

    public Task<bool> RemoveSourceAsync(string path, CancellationToken ct) =>
        MutateAsync(() => RemoveSourceCoreAsync(path, ct), ct);

    public Task<ChannelState?> UpdateSourceAsync(string path, SourceConfig newConfig, CancellationToken ct) =>
        MutateAsync(() => UpdateSourceCoreAsync(path, newConfig, ct), ct);

    private async Task<T> MutateAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await _mutations.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _mutations.Release();
        }
    }

    private async Task<bool> EnableCoreAsync(string path, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        var source = FindSource(normalizedPath);
        if (source == null)
            return false;
        if (source.Enabled)
            return false;

        var newSources = UpdateSourceInList(normalizedPath, (s, _) => { var c = s.Clone(); c.Enabled = true; return c; });
        await SaveConfigAsync(newSources, ct);

        try
        {
            var enabledSource = source.Clone();
            enabledSource.Enabled = true;
            await _sourceManager.AttachAsync(enabledSource, ct);
            _logger.LogInformation("Channel '{Path}' enabled", normalizedPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to enable channel '{Path}'", normalizedPath);
            _changes.Publish(new ChannelChange(normalizedPath, ChannelChangeKind.Updated));
            return false;
        }

        _changes.Publish(new ChannelChange(normalizedPath, ChannelChangeKind.Updated));
        return true;
    }

    private async Task<bool> DisableCoreAsync(string path, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        var source = FindSource(normalizedPath);
        if (source == null)
            return false;
        if (!source.Enabled)
            return false;

        if (!await _sourceManager.DetachAsync(normalizedPath, ct))
            return false;

        var newSources = UpdateSourceInList(normalizedPath, (s, _) => { var c = s.Clone(); c.Enabled = false; return c; });
        await SaveConfigAsync(newSources, ct);

        _changes.Publish(new ChannelChange(normalizedPath, ChannelChangeKind.Updated));
        _logger.LogInformation("Channel '{Path}' disabled", normalizedPath);
        return true;
    }

    private async Task<ChannelState?> AddSourceCoreAsync(SourceConfig config, CancellationToken ct)
    {
        config.Path = SourceConfig.NormalizePath(config.Path);
        var existing = FindSource(config.Path);
        if (existing != null)
            return null;

        var newSources = _configProvider.Current.Sources.ToList();
        newSources.Add(config);
        await SaveConfigAsync(newSources, ct);

        if (config.Enabled)
        {
            try
            {
                await _sourceManager.AttachAsync(config, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to start producer for '{Path}'", config.Path);
            }
        }

        _changes.Publish(new ChannelChange(config.Path, ChannelChangeKind.Added));

        var channel = _channelRegistry.TryGetChannel(config.Path);
        return new ChannelState(config, channel);
    }

    private async Task<bool> RemoveSourceCoreAsync(string path, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        var source = FindSource(normalizedPath);
        if (source == null)
            return false;

        await _sourceManager.DetachAsync(normalizedPath, ct);

        var newSources = _configProvider.Current.Sources
            .Where(s => !s.Path.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        await SaveConfigAsync(newSources, ct);

        _changes.Publish(new ChannelChange(normalizedPath, ChannelChangeKind.Removed));
        _logger.LogInformation("Channel '{Path}' removed", normalizedPath);
        return true;
    }

    private async Task<ChannelState?> UpdateSourceCoreAsync(string path, SourceConfig newConfig, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        newConfig.Path = SourceConfig.NormalizePath(newConfig.Path);

        var existing = FindSource(normalizedPath);
        if (existing == null)
            return null;

        var pathChanged = !existing.Path.Equals(newConfig.Path, StringComparison.OrdinalIgnoreCase);

        if (pathChanged)
        {
            var existingWithNewPath = FindSource(newConfig.Path);
            if (existingWithNewPath != null)
                return null;

            await _sourceManager.DetachAsync(normalizedPath, ct);

            var newSources = _configProvider.Current.Sources
                .Select(s => s.Path.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase) ? newConfig : s)
                .ToList();
            await SaveConfigAsync(newSources, ct);

            if (newConfig.Enabled)
            {
                try
                {
                    await _sourceManager.AttachAsync(newConfig, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to restart producer for '{Path}'", newConfig.Path);
                }
            }
        }
        else
        {
            var wasEnabled = existing.Enabled;
            var shouldBeEnabled = newConfig.Enabled;

            var newSources = _configProvider.Current.Sources
                .Select(s => s.Path.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase) ? newConfig : s)
                .ToList();
            await SaveConfigAsync(newSources, ct);

            if (wasEnabled && !shouldBeEnabled)
            {
                await _sourceManager.DetachAsync(normalizedPath, ct);
            }
            else if (!wasEnabled && shouldBeEnabled)
            {
                try
                {
                    await _sourceManager.AttachAsync(newConfig, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to start producer for '{Path}'", normalizedPath);
                }
            }
            else if (wasEnabled && shouldBeEnabled)
            {
                await _sourceManager.DetachAsync(normalizedPath, ct);
                try
                {
                    await _sourceManager.AttachAsync(newConfig, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to restart producer for '{Path}'", normalizedPath);
                }
            }
        }

        _changes.Publish(new ChannelChange(
            newConfig.Path,
            ChannelChangeKind.Updated,
            pathChanged ? normalizedPath : null));

        var channel = _channelRegistry.TryGetChannel(newConfig.Path);
        return new ChannelState(newConfig, channel);
    }

    private SourceConfig? FindSource(string path)
    {
        return _configProvider.Current.Sources
            .FirstOrDefault(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    }

    private List<SourceConfig> UpdateSourceInList(string path, Func<SourceConfig, bool, SourceConfig> updater)
    {
        return _configProvider.Current.Sources
            .Select(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ? updater(s, true) : s)
            .ToList();
    }

    private async Task SaveConfigAsync(List<SourceConfig> newSources, CancellationToken ct)
    {
        var current = _configProvider.Current;
        current.Sources = newSources;
        await _configProvider.SaveAsync(current, ct);
    }
}
