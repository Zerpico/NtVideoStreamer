using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Configuration;
using NtStreamer.Application.Realtime;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Access;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

internal sealed class ChannelService : IChannelService
{
    private readonly ISourceManager _sourceManager;
    private readonly ChannelStatusStore _statuses;
    private readonly ICaptureDeviceService? _devices;
    private readonly IChannelRegistry _channelRegistry;
    private readonly IAppConfigurationProvider<ServerConfig> _configProvider;
    private readonly IChannelChangeBus _changes;
    private readonly ILogger<ChannelService> _logger;
    private readonly IServerAccessPolicy? _accessPolicy;

    // Все изменения Sources - read-modify-write: без сериализации два параллельных
    // enable/disable/update теряют изменения друг друга.
    private readonly SemaphoreSlim _mutations = new(1, 1);

    public ChannelService(
        ISourceManager sourceManager,
        IChannelRegistry channelRegistry,
        IAppConfigurationProvider<ServerConfig> configProvider,
        IChannelChangeBus changes,
        ILogger<ChannelService> logger, ChannelStatusStore statuses, ICaptureDeviceService? devices = null,
        IServerAccessPolicy? accessPolicy = null)
    {
        _sourceManager = sourceManager;
        _statuses = statuses;
        _devices = devices;
        _channelRegistry = channelRegistry;
        _configProvider = configProvider;
        _changes = changes;
        _logger = logger;
        _accessPolicy = accessPolicy;
    }

    public Task<IReadOnlyList<ChannelState>> GetAllChannelsAsync(CancellationToken ct)
    {
        var sources = _configProvider.Current.Sources;
        var result = new List<ChannelState>(sources.Count);

        foreach (var source in sources)
        {
            result.Add(Snapshot(source));
        }

        return Task.FromResult<IReadOnlyList<ChannelState>>(result);
    }

    public Task<ChannelState?> GetChannelAsync(string path, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        var source = FindSource(normalizedPath);

        if (source == null)
            return Task.FromResult<ChannelState?>(null);

        return Task.FromResult<ChannelState?>(Snapshot(source));
    }

    private ChannelState Snapshot(SourceConfig source) => new(source, _channelRegistry.TryGetChannel(source.Path),
        source.Enabled ? _statuses.Find(source.Path)?.Status ?? ChannelStatus.Starting : ChannelStatus.Disabled);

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
        if (_accessPolicy?.IsDemoMode == true)
            throw new DemoModeException();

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
        {
            if (_statuses.Find(source.Path)?.Status.Phase != ChannelPhase.Stopped) return true;
            ct.ThrowIfCancellationRequested();
            if (!await _sourceManager.DetachAsync(source.Path, CancellationToken.None))
                throw new InvalidOperationException($"Failed to detach source '{source.Path}'.");
            await StartAsync(source, CancellationToken.None);
            return true;
        }

        var enabledSource = source.Clone();
        enabledSource.Enabled = true;
        CheckDeviceAvailability(enabledSource);
        var newSources = UpdateSourceInList(normalizedPath, (_, _) => enabledSource);
        await SaveConfigAsync(newSources, ct);
        var started = await ApplyAndNotifyAsync(() => StartAsync(enabledSource, CancellationToken.None),
            new ChannelChange(normalizedPath, ChannelChangeKind.Updated));
        if (started)
            _logger.LogInformation("Channel '{Path}' enabled", normalizedPath);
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

        var newSources = UpdateSourceInList(normalizedPath, (s, _) =>
        {
            var c = s.Clone();
            c.Enabled = false;
            return c;
        });

        await SaveConfigAsync(newSources, ct);
        if (!await ApplyAndNotifyAsync(() => _sourceManager.DetachAsync(normalizedPath, CancellationToken.None),
                new ChannelChange(normalizedPath, ChannelChangeKind.Updated)))
            return false;
        _logger.LogInformation("Channel '{Path}' disabled", normalizedPath);
        return true;
    }

    private async Task<ChannelState?> AddSourceCoreAsync(SourceConfig config, CancellationToken ct)
    {
        config.Path = SourceConfig.NormalizePath(config.Path);
        var existing = FindSource(config.Path);
        if (existing != null)
            return null;

        CheckDeviceAvailability(config);
        var newSources = _configProvider.Current.Sources.ToList();
        newSources.Add(config);
        await SaveConfigAsync(newSources, ct);

        await ApplyAndNotifyAsync(() => config.Enabled ? StartAsync(config, CancellationToken.None) : Task.FromResult(true),
            new ChannelChange(config.Path, ChannelChangeKind.Added));

        return Snapshot(config);
    }

    private async Task<bool> RemoveSourceCoreAsync(string path, CancellationToken ct)
    {
        var normalizedPath = SourceConfig.NormalizePath(path);
        var source = FindSource(normalizedPath);
        if (source == null)
            return false;

        var newSources = _configProvider.Current.Sources
            .Where(s => !s.Path.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        await SaveConfigAsync(newSources, ct);

        if (!await ApplyAndNotifyAsync(() => _sourceManager.DetachAsync(normalizedPath, CancellationToken.None),
                new ChannelChange(normalizedPath, ChannelChangeKind.Removed)))
            return false;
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
        if (pathChanged && FindSource(newConfig.Path) != null)
            return null;

        CheckDeviceAvailability(newConfig, existing);
        var newSources = _configProvider.Current.Sources
            .Select(s => s.Path.Equals(normalizedPath, StringComparison.OrdinalIgnoreCase) ? newConfig : s)
            .ToList();
        await SaveConfigAsync(newSources, ct);

        await ApplyAndNotifyAsync(async () =>
        {
            if (existing.Enabled && !await _sourceManager.DetachAsync(normalizedPath, CancellationToken.None))
                throw new InvalidOperationException($"Failed to detach source '{normalizedPath}'.");
            return !newConfig.Enabled || await StartAsync(newConfig, CancellationToken.None);
        }, new ChannelChange(newConfig.Path, ChannelChangeKind.Updated, pathChanged ? normalizedPath : null));

        return Snapshot(newConfig);
    }

    /// <summary> Запуск источника; false - источник не создан (ошибка в логе) </summary>
    private async Task<bool> StartAsync(SourceConfig config, CancellationToken ct)
    {
        try
        {
            return await _sourceManager.AttachAsync(config, ct) is not null;
        }
        catch (Exception ex) when (ex is not CaptureDeviceBusyException)
        {
            _logger.LogError(ex, "Failed to start producer for '{Path}'", config.Path);
            return false;
        }
    }

    // Только при изменении конфига, внутри _mutations. Starting учитываем до открытия сессии,
    // чтобы два последовательных запроса не успели записать одну и ту же камеру.
    private void CheckDeviceAvailability(SourceConfig candidate, SourceConfig? previous = null)
    {
        if (candidate is not DeviceSourceConfig { Enabled: true } device) return;
        foreach (var id in new[] { device.VideoDeviceId, device.AudioDeviceId })
        {
            if (id is null) continue;
            bool Uses(DeviceSourceConfig d) => string.Equals(d.VideoDeviceId, id, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.AudioDeviceId, id, StringComparison.OrdinalIgnoreCase);
            bool StartingOrLive(DeviceSourceConfig d) => _statuses.Find(d.Path)?.Status.Phase is ChannelPhase.Starting or ChannelPhase.Live;
            if (_configProvider.Current.Sources.OfType<DeviceSourceConfig>().Any(d => d.Enabled && d != previous && Uses(d) && StartingOrLive(d)))
                throw CaptureDeviceBusyException.InUse(id);
            if (_devices?.IsBusy(id) == true && !(previous is DeviceSourceConfig { Enabled: true } own && Uses(own) && StartingOrLive(own)))
                throw CaptureDeviceBusyException.InUse(id);
        }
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

    private Task SaveConfigAsync(List<SourceConfig> newSources, CancellationToken ct) =>
        _configProvider.SaveAsync(_configProvider.Current.WithSources(newSources), ct);

    // Конфиг уже записан: подписчикам нужно перечитать его даже при ошибке запуска.
    private async Task<bool> ApplyAndNotifyAsync(Func<Task<bool>> apply, ChannelChange change)
    {
        try { return await apply(); }
        finally { _changes.Publish(change); }
    }
}
