using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.Services;

/// <summary>
/// Реестр продьюсеров + владелец жизненного цикла привязки. Как <see cref="IHostedService"/>:
/// на старте открывает «ворота» привязки (<see cref="_isRunning"/>), на остановке гарантированно
/// останавливает ВСЕ оставшиеся продьюсеры и очищает каналы — safety-net независимо от того,
/// кто их привязал (SourceManager обычно снимает свои раньше, здесь подчищаются остатки).
/// </summary>
internal sealed class ProducerRegistryService : IProducerRegistry, IHostedService
{
    private readonly IChannelRegistryInternal _channels;
    private readonly ConcurrentDictionary<string, IMediaProducer> _producers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<ProducerRegistryService> _logger;
    private volatile bool _isRunning;

    public ProducerRegistryService(IChannelRegistryInternal channels, ILogger<ProducerRegistryService> logger)
    {
        _channels = channels;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken ct)
    {
        _isRunning = true;
        _logger.LogInformation("ProducerRegistry started (attach gate open)");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (!_isRunning)
            return;
        _isRunning = false;

        _logger.LogWarning("ProducerRegistry stopping — draining producers and channels...");
        await StopAllAsync(ct).ConfigureAwait(false);
        _channels.Clear();
        _logger.LogInformation("ProducerRegistry stopped");
    }

    public async Task<IMediaChannel> AttachProducerAsync(IMediaProducer producer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(producer);
        if (!_isRunning)
            throw new InvalidOperationException("ProducerRegistry is not running.");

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
            // Треки могли уже проинициализироваться (упал StartAsync) — такой канал одноразовый
            // и без продьюсера бесполезен. Оставить его = получить «already has tracks initialized»
            // на следующей попытке включения того же пути.
            _channels.RemoveChannel(producer.Path);
            throw;
        }
    }

    public async Task DetachProducerAsync(IMediaProducer producer, CancellationToken ct)
    {
        if (producer == null)
            return;
        if (!_producers.TryGetValue(producer.Path, out var existing) || !ReferenceEquals(existing, producer))
            return;

        try
        {
            await producer.StopAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Producer '{Path}' StopAsync threw", producer.Path);
        }

        _producers.TryRemove(producer.Path, out _);

        // Канал убираем ВСЕГДА, даже если на нём висят зрители. Причины:
        //   * MediaChannel.InitializeTracks одноразовый — переживший detach канал
        //     с уже заполненными треками ломает повторный attach того же пути;
        //   * без продьюсера канал всё равно мёртв, и подписчики (RTSP-сессии,
        //     MSE-мьюксер) должны узнать об этом сразу — RemoveChannel диспозит их
        //     и поднимает ChannelRemoved, по которому рвутся соединения;
        //   * выключенный путь после этого не резолвится через TryGetChannel.
        _channels.RemoveChannel(producer.Path);
    }

    /// <summary> Внутренняя остановка всех продьюсеров </summary>
    private async Task StopAllAsync(CancellationToken ct)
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