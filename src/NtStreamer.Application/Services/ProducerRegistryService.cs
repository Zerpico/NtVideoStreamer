using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.Services;

public sealed class ProducerRegistryService : IProducerRegistry
{
    private readonly ChannelRegistryService _channels;
    private readonly ConcurrentDictionary<string, IMediaProducer> _producers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<ProducerRegistryService> _logger;
    private volatile bool _isRunning;

    public ProducerRegistryService(ChannelRegistryService channels, ILogger<ProducerRegistryService> logger)
    {
        _channels = channels;
        _logger = logger;
    }

    internal bool IsRunning
    {
        get => _isRunning;
        set => _isRunning = value;
    }

    // ── IProducerRegistry ─────────────────────────────────────────

    public async Task<IMediaChannel> AttachProducerAsync(IMediaProducer producer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(producer);
        if (!_isRunning) throw new InvalidOperationException("StreamingCore is not running.");

        var channel = _channels.GetOrCreateChannel(producer.Path);
        if (!_producers.TryAdd(producer.Path, producer))
            throw new InvalidOperationException($"Channel '{producer.Path}' already has a producer.");

        try
        {
            channel.InitializeTracks(producer.Tracks);
            await producer.StartAsync(channel, ct).ConfigureAwait(false);
            _logger.LogInformation("Producer '{Type}' attached to '{Path}' with {Tracks} tracks",
                producer.GetType().Name, producer.Path, producer.Tracks.Count);
            return channel;
        }
        catch
        {
            _producers.TryRemove(producer.Path, out _);
            throw;
        }
    }

    public async Task DetachProducerAsync(IMediaProducer producer, CancellationToken ct)
    {
        if (producer == null) return;
        if (!_producers.TryGetValue(producer.Path, out var existing) || !ReferenceEquals(existing, producer))
            return;

        try { await producer.StopAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogWarning(ex, "Producer '{Path}' StopAsync threw", producer.Path); }

        _producers.TryRemove(producer.Path, out _);

        var channel = _channels.TryGetChannel(producer.Path);
        if (channel != null && channel.SubscriberCount == 0)
            _channels.RemoveChannel(producer.Path);
    }

    // ── Internal ──────────────────────────────────────────────────

    internal async Task StopAllAsync(CancellationToken ct)
    {
        var snapshot = _producers.ToArray();
        _producers.Clear();
        foreach (var (path, producer) in snapshot)
        {
            try
            {
                await producer.StopAsync(ct).ConfigureAwait(false);
                await producer.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error stopping producer on '{Path}'", path);
            }
        }
    }
}
