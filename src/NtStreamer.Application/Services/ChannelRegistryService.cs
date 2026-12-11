using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Realtime;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Application.Services;

internal sealed class ChannelRegistryService : IChannelRegistry, IChannelRegistryInternal
{
    private readonly ConcurrentDictionary<string, MediaChannel> _channels = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILoggerFactory _loggerFactory;
    private readonly IOptions<CommonConfig> _options;
    private readonly IMetricsSink _metricsSink;
    private readonly IChannelChangeBus _changes;
    private readonly ChannelStatusStore _statuses;
    private readonly ILogger<ChannelRegistryService> _logger;

    public event Action<string>? ChannelRemoved;

    // Канал получил треки от продьюсера - на это событие ждёт IChannelRegistry.WaitForProducerAsync.
    private event Action<MediaChannel>? ChannelReady;

    public ChannelRegistryService(
        IOptions<CommonConfig> options,
        IMetricsSink metricsSink,
        IChannelChangeBus changes,
        ILoggerFactory loggerFactory, ChannelStatusStore statuses)
    {
        _options = options;
        _statuses = statuses;
        _metricsSink = metricsSink;
        _changes = changes;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<ChannelRegistryService>();
    }

    public IEnumerable<MediaChannel> Channels => _channels.Values;

    IProducerChannel IChannelRegistryInternal.GetOrCreateChannel(string path) => GetOrCreateChannel(path);
    bool IChannelRegistryInternal.RemoveChannel(string path) => RemoveChannel(path);
    void IChannelRegistryInternal.Clear() => Clear();

    IMediaChannel? IChannelRegistry.TryGetChannel(string path) => TryGetChannel(path);

    async Task<IMediaChannel> IChannelRegistry.WaitForProducerAsync(
        string path, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var existing = TryGetChannel(path);
        if (existing != null && existing.Tracks.Count > 0)
            return existing;

        // Канал под ожидание НЕ создаём: пустой "фантом" остался бы в реестре, если продьюсер
        // так и не появился (путь выключен или его вообще нет), и TryGetChannel начал бы
        // отдавать выключенный канал. Ждём по событию реестра, которое поднимает сам канал,
        // когда продьюсер инициализировал треки.
        var tcs = new TaskCompletionSource<IMediaChannel>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReady(MediaChannel c)
        {
            if (string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase))
                tcs.TrySetResult(c);
        }

        ChannelReady += OnReady;
        try
        {
            // Продьюсер мог успеть подключиться, пока вешали обработчик.
            var appeared = TryGetChannel(path);
            if (appeared != null && appeared.Tracks.Count > 0)
                return appeared;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            using var registration = cts.Token.Register(
                static state => ((TaskCompletionSource<IMediaChannel>)state!).TrySetCanceled(), tcs);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            ChannelReady -= OnReady;
        }
    }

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
        _changes.Publish(new ChannelChange(path, ChannelChangeKind.Updated));
        _logger.LogInformation("Channel '{Path}' removed", path);
        return true;
    }

    public void Clear()
    {
        foreach (var channel in _channels.Values)
        {
            try
            { channel.Dispose(); }
            catch { /* ignore */ }
        }
        _channels.Clear();
    }

    private MediaChannel CreateChannel(string path)
    {
        var logger = _loggerFactory.CreateLogger($"NtStreamer.Application.MediaChannel({path})");
        _logger.LogInformation("Channel '{Path}' created", path);
        var channel = new MediaChannel(path, _options.Value, _metricsSink, logger) { Run = _statuses.Find(path) };
        channel.Ready += c =>
        {
            ChannelReady?.Invoke(c);
            _changes.Publish(new ChannelChange(c.Path, ChannelChangeKind.Updated));
        };
        return channel;
    }
}
