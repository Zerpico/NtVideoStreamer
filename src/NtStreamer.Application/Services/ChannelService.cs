using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Services;

public sealed class ChannelService : IChannelService
{
    private readonly ISourceManager _sourceManager;
    private readonly ChannelRegistryService _channelRegistry;
    private readonly IAppConfigurationProvider<ServerConfig> _configProvider;
    private readonly ILogger<ChannelService> _logger;

    public ChannelService(
        ISourceManager sourceManager,
        ChannelRegistryService channelRegistry,
        IAppConfigurationProvider<ServerConfig> configProvider,
        ILogger<ChannelService> logger)
    {
        _sourceManager = sourceManager;
        _channelRegistry = channelRegistry;
        _configProvider = configProvider;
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
        var source = _configProvider.Current.Sources
            .FirstOrDefault(s => s.Path.Trim('\\').Trim('/').Equals(path.Trim('\\').Trim('/'), StringComparison.OrdinalIgnoreCase));

        if (source == null)
            return Task.FromResult<ChannelState?>(null);

        var channel = _channelRegistry.TryGetChannel(path);
        return Task.FromResult<ChannelState?>(new ChannelState(source, channel));
    }

    public async Task<bool> EnableAsync(string path, CancellationToken ct)
    {
        var source = FindSource(path);
        if (source == null) return false;
        if (source.Enabled) return false;

        var newSources = UpdateSourceInList(path, CloneWithEnabled);
        await SaveConfigAsync(newSources, ct);

        try
        {
            await _sourceManager.AttachAsync(CloneWithEnabled(source, true), ct);
            _logger.LogInformation("Channel '{Path}' enabled", path);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to enable channel '{Path}'", path);
            return false;
        }
    }

    public async Task<bool> DisableAsync(string path, CancellationToken ct)
    {
        var source = FindSource(path);
        if (source == null) return false;
        if (!source.Enabled) return false;

        await _sourceManager.DetachAsync(path, ct);

        var newSources = UpdateSourceInList(path, CloneWithEnabled);
        await SaveConfigAsync(newSources, ct);

        _logger.LogInformation("Channel '{Path}' disabled", path);
        return true;
    }

    public async Task<ChannelState?> AddSourceAsync(SourceConfig config, CancellationToken ct)
    {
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

        var channel = _channelRegistry.TryGetChannel(config.Path);
        return new ChannelState(config, channel);
    }

    public async Task<bool> RemoveSourceAsync(string path, CancellationToken ct)
    {
        var source = FindSource(path);
        if (source == null) return false;

        await _sourceManager.DetachAsync(path, ct);

        var newSources = _configProvider.Current.Sources
            .Where(s => !s.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            .ToList();
        await SaveConfigAsync(newSources, ct);

        _logger.LogInformation("Channel '{Path}' removed", path);
        return true;
    }

    public async Task<ChannelState?> UpdateSourceAsync(string path, SourceConfig newConfig, CancellationToken ct)
    {
        var existing = FindSource(path);
        if (existing == null) return null;

        var pathChanged = !existing.Path.Equals(newConfig.Path, StringComparison.OrdinalIgnoreCase);

        if (pathChanged)
        {
            var existingWithNewPath = FindSource(newConfig.Path);
            if (existingWithNewPath != null)
                return null;

            await _sourceManager.DetachAsync(path, ct);

            var newSources = _configProvider.Current.Sources
                .Select(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ? newConfig : s)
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
                .Select(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ? newConfig : s)
                .ToList();
            await SaveConfigAsync(newSources, ct);

            if (wasEnabled && !shouldBeEnabled)
            {
                await _sourceManager.DetachAsync(path, ct);
            }
            else if (!wasEnabled && shouldBeEnabled)
            {
                try
                {
                    await _sourceManager.AttachAsync(newConfig, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to start producer for '{Path}'", path);
                }
            }
            else if (wasEnabled && shouldBeEnabled)
            {
                await _sourceManager.DetachAsync(path, ct);
                try
                {
                    await _sourceManager.AttachAsync(newConfig, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to restart producer for '{Path}'", path);
                }
            }
        }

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

    private static SourceConfig CloneWithEnabled(SourceConfig source, bool enabled)
    {
        return source switch
        {
            FileSourceConfig fsc => new FileSourceConfig
            {
                Path = fsc.Path,
                Enabled = enabled,
                FilePath = fsc.FilePath,
                Loop = fsc.Loop
            },
            GeneratorSourceConfig gsc => new GeneratorSourceConfig
            {
                Path = gsc.Path,
                Enabled = enabled,
                Width = gsc.Width,
                Height = gsc.Height,
                Fps = gsc.Fps
            },
            _ => throw new InvalidOperationException($"Unknown source type: {source.GetType().Name}")
        };
    }

    private async Task SaveConfigAsync(List<SourceConfig> newSources, CancellationToken ct)
    {
        var current = _configProvider.Current;
        current.Sources = newSources;
        await _configProvider.SaveAsync(current, ct);
    }
}
