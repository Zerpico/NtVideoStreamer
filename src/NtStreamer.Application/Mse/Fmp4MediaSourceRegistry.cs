using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.Mse;

public interface IFmp4MediaSourceRegistry
{
    Fmp4MediaSource? GetOrCreate(string channelPath, IMediaChannel channel, ILogger? logger = null);
    void Remove(string channelPath);
    Fmp4MediaSource? TryGet(string channelPath);
}

public sealed class Fmp4MediaSourceRegistry : IFmp4MediaSourceRegistry, IDisposable
{
    private readonly ConcurrentDictionary<string, Fmp4MediaSource> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<Fmp4MediaSourceRegistry> _logger;
    private readonly IChannelRegistry _channelRegistry;
    private volatile bool _disposed;

    public Fmp4MediaSourceRegistry(
        IChannelRegistry channelRegistry,
        ILogger<Fmp4MediaSourceRegistry>? logger = null)
    {
        _channelRegistry = channelRegistry ?? throw new ArgumentNullException(nameof(channelRegistry));
        _logger = logger ?? NullLogger<Fmp4MediaSourceRegistry>.Instance;

        _channelRegistry.ChannelRemoved += OnChannelRemoved;
    }

    public Fmp4MediaSource? GetOrCreate(string channelPath, IMediaChannel channel, ILogger? logger = null)
    {
        if (_disposed) return null;

        return _sources.GetOrAdd(channelPath, path =>
        {
            var source = new Fmp4MediaSource(channel, logger: logger);
            _logger.LogInformation("Created Fmp4MediaSource for channel {ChannelPath}", path);
            return source;
        });
    }

    public void Remove(string channelPath)
    {
        if (_sources.TryRemove(channelPath, out var source))
        {
            source.Dispose();
            _logger.LogInformation("Removed Fmp4MediaSource for channel {ChannelPath}", channelPath);
        }
    }

    public Fmp4MediaSource? TryGet(string channelPath)
    {
        _sources.TryGetValue(channelPath, out var source);
        return source;
    }

    private void OnChannelRemoved(string channelPath)
    {
        Remove(channelPath);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _channelRegistry.ChannelRemoved -= OnChannelRemoved;

        foreach (var kvp in _sources)
        {
            kvp.Value.Dispose();
        }
        _sources.Clear();
    }
}
