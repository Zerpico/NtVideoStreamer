using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Configuration;

namespace NtStreamer.Application.Services;

public sealed class ChannelRegistryService : IChannelRegistry
{
    private readonly ConcurrentDictionary<string, MediaChannel> _channels = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILoggerFactory _loggerFactory;
    private readonly IOptions<CommonConfig> _options;
    private readonly IOptions<TelemetryConfig> _telemetryOptions;
    private readonly ILogger<ChannelRegistryService> _logger;

    public event Action<string>? ChannelRemoved;

    public ChannelRegistryService(IOptions<CommonConfig> options, IOptions<TelemetryConfig> telemetryOptions, ILoggerFactory loggerFactory)
    {
        _options = options;
        _telemetryOptions = telemetryOptions;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<ChannelRegistryService>();
    }

    public IEnumerable<MediaChannel> Channels => _channels.Values;

    // ── IChannelRegistry ──────────────────────────────────────────

    IMediaChannel? IChannelRegistry.TryGetChannel(string path) => TryGetChannel(path);

    async Task<IMediaChannel> IChannelRegistry.WaitForProducerAsync(
        string path, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var channel = GetOrCreateChannel(path);
        if (channel.Tracks.Count > 0) return channel;

        var tcs = new TaskCompletionSource<IMediaChannel>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReady(MediaChannel c) => tcs.TrySetResult(c);
        void OnClosed(MediaChannel c) => tcs.TrySetException(
            new InvalidOperationException($"Channel '{c.Path}' closed before producer attached."));
        channel.Ready += OnReady; channel.Closed += OnClosed;
        if (channel.Tracks.Count > 0) tcs.TrySetResult(channel);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        cts.Token.Register(() => tcs.TrySetCanceled(cts.Token));
        return await tcs.Task.ContinueWith(t => {
            channel.Ready -= OnReady; channel.Closed -= OnClosed; cts.Dispose();
            return t.GetAwaiter().GetResult();
        }, TaskScheduler.Default).ConfigureAwait(false);
    }

    // ── Public API ────────────────────────────────────────────────

    public MediaChannel? TryGetChannel(string path) =>
        _channels.TryGetValue(path, out var channel) ? channel : null;

    public MediaChannel GetOrCreateChannel(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return _channels.GetOrAdd(path, CreateChannel);
    }

    internal bool RemoveChannel(string path)
    {
        if (!_channels.TryRemove(path, out var channel))
            return false;

        ChannelRemoved?.Invoke(path);
        channel.Dispose();
        _logger.LogInformation("Channel '{Path}' removed", path);
        return true;
    }

    public void Clear()
    {
        foreach (var channel in _channels.Values)
        {
            try { channel.Dispose(); } catch { /* ignore */ }
        }
        _channels.Clear();
    }

    private MediaChannel CreateChannel(string path)
    {
        var logger = _loggerFactory.CreateLogger($"NtStreamer.Application.MediaChannel({path})");
        _logger.LogInformation("Channel '{Path}' created", path);
        return new MediaChannel(path, _options.Value, _telemetryOptions.Value, logger);
    }
}
