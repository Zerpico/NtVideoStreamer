using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

public sealed class StreamingCore : IHostedService, IChannelRegistry, IProducerRegistry, IDisposable
{
    private readonly ILogger<StreamingCore> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IOptions<CommonConfig> _channelOptions;
    private readonly ConcurrentDictionary<string, ChannelEntry> _channels = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _isRunning;

    public StreamingCore(IOptions<CommonConfig> channelOptions, ILoggerFactory loggerFactory)
    {
        _channelOptions = channelOptions;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<StreamingCore>();
    }

    public IEnumerable<MediaChannel> Channels
    {
        get { foreach (var e in _channels.Values) yield return e.Channel; }
    }

    // ── IChannelRegistry ──────────────────────────────────────────
    IMediaChannel? IChannelRegistry.TryGetChannel(string path) => TryGetChannel(path);

    async Task<IMediaChannel> IChannelRegistry.WaitForProducerAsync(
        string path, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var channel = GetOrCreateChannel(path);
        if (channel.HasProducer) return channel;

        var tcs = new TaskCompletionSource<IMediaChannel>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReady(MediaChannel c) => tcs.TrySetResult(c);
        void OnClosed(MediaChannel c) => tcs.TrySetException(
            new InvalidOperationException($"Channel '{c.Path}' closed before producer attached."));
        channel.Ready += OnReady; channel.Closed += OnClosed;
        if (channel.HasProducer) tcs.TrySetResult(channel);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        cts.Token.Register(() => tcs.TrySetCanceled(cts.Token));
        return await tcs.Task.ContinueWith(t => {
            channel.Ready -= OnReady; channel.Closed -= OnClosed; cts.Dispose();
            return t.GetAwaiter().GetResult();
        }, TaskScheduler.Default).ConfigureAwait(false);
    }

    // ── IHostedService ────────────────────────────────────────────
    public Task StartAsync(CancellationToken ct) { _isRunning = true; _logger.LogInformation("StreamingCore started"); return Task.CompletedTask; }

    public async Task StopAsync(CancellationToken ct)
    {
        _isRunning = false;
        _logger.LogInformation("StreamingCore stopping, closing {Count} channels...", _channels.Count);
        var snapshot = _channels.Values.ToArray(); _channels.Clear();
        foreach (var entry in snapshot)
        {
            if (entry.Producer is { } prod)
            {
                try { await prod.StopAsync(ct).ConfigureAwait(false); await prod.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) { _logger.LogWarning(ex, "Error stopping producer on '{Path}'", entry.Channel.Path); }
            }
            try { entry.Channel.Dispose(); } catch (Exception ex) { _logger.LogWarning(ex, "Error disposing channel '{Path}'", entry.Channel.Path); }
        }
        _logger.LogInformation("StreamingCore stopped");
    }

    // ── Public API (for producers) ────────────────────────────────
    public MediaChannel GetOrCreateChannel(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return _channels.GetOrAdd(path, CreateEntry).Channel;
    }

    public MediaChannel? TryGetChannel(string path) =>
        _channels.TryGetValue(path, out var entry) ? entry.Channel : null;

    public async Task<IMediaChannel> AttachProducerAsync(IMediaProducer producer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(producer);
        if (!_isRunning) throw new InvalidOperationException("StreamingCore is not running.");
        var entry = _channels.GetOrAdd(producer.Path, CreateEntry);
        var prev = Interlocked.CompareExchange(ref entry.Producer, producer, null);
        if (prev != null) throw new InvalidOperationException($"Channel '{producer.Path}' already has producer '{prev.GetType().Name}'.");
        try
        {
            entry.Channel.InitializeTracks(producer.Tracks);
            await producer.StartAsync(entry.Channel, ct).ConfigureAwait(false);
            _logger.LogInformation("Producer '{Type}' attached to '{Path}' with {Tracks} tracks",
                producer.GetType().Name, producer.Path, producer.Tracks.Count);
            return entry.Channel;
        }
        catch { Interlocked.CompareExchange(ref entry.Producer, null, producer); throw; }
    }

    public async Task DetachProducerAsync(IMediaProducer producer, CancellationToken ct)
    {
        if (producer == null) return;
        if (!_channels.TryGetValue(producer.Path, out var entry) || !ReferenceEquals(entry.Producer, producer)) return;
        try { await producer.StopAsync(ct).ConfigureAwait(false); } catch (Exception ex) { _logger.LogWarning(ex, "Producer '{Path}' StopAsync threw", producer.Path); }
        Interlocked.Exchange(ref entry.Producer, null);
        if (entry.Channel.SubscriberCount == 0)
        {
            _channels.TryRemove(producer.Path, out _);
            entry.Channel.Dispose();
            _logger.LogInformation("Channel '{Path}' removed", producer.Path);
        }
    }

    private ChannelEntry CreateEntry(string path)
    {
        var logger = _loggerFactory.CreateLogger($"NtStreamer.Application.MediaChannel({path})");
        _logger.LogInformation("Channel '{Path}' created", path);
        return new ChannelEntry { Channel = new MediaChannel(path, _channelOptions.Value, logger) };
    }

    public void Dispose() { try { StopAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch { } }

    private sealed class ChannelEntry { public MediaChannel Channel = default!; public IMediaProducer? Producer; }
}


