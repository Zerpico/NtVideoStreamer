using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Media;

namespace NtStreamer.Core;

/// <summary>
/// Центральный хаб трансляций. Управляет реестром каналов (по URL-path)
/// и привязкой продьюсеров.
///
/// Архитектура (потокобезопасная, lock-free на горячем пути):
///
///   IMediaProducer  ──Publish──►  MediaChannel  ──Deliver──►  IMediaSubscriber*  ──►  socket
///                                    ▲                                   ▲
///                                    │                                   │
///                          AttachProducerAsync                    GetOrCreateChannel
///                                    │                                   │
///                                StreamingCore  ◄──────────────────  RTSP/RTMP/WebRTC adapter
///
/// Правила:
///   * Один канал на путь. Канал создаётся либо продьюсером (push), либо
///     подписчиком (subscriber приходит раньше, и ждёт продьюсера).
///   * Один продьюсер на канал. Повторная попытка вызывает исключение.
///   * Подписчиков сколько угодно.
/// </summary>
public sealed class StreamingCore : IHostedService, IDisposable
{
    private readonly ILogger<StreamingCore> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IOptions<CommonConfig> _channelOptions;

    private readonly ConcurrentDictionary<string, ChannelEntry> _channels =
        new(StringComparer.OrdinalIgnoreCase);

    private volatile bool _isRunning;

    public StreamingCore(IOptions<CommonConfig> channelOptions, ILoggerFactory loggerFactory)
    {
        _channelOptions = channelOptions;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<StreamingCore>();
    }

    /// <summary> Все известные каналы (диагностика). </summary>
    public IEnumerable<MediaChannel> Channels
    {
        get
        {
            foreach (var e in _channels.Values)
                yield return e.Channel;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _isRunning = true;
        _logger.LogInformation("StreamingCore started");
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _isRunning = false;
        _logger.LogInformation("StreamingCore stopping, closing {Count} channels...", _channels.Count);

        var snapshot = _channels.Values.ToArray();
        _channels.Clear();

        foreach (var entry in snapshot)
        {
            try
            {
                if (entry.Producer is { } prod)
                {
                    await prod.StopAsync(cancellationToken).ConfigureAwait(false);
                    await prod.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error stopping producer on '{Path}'", entry.Channel.Path);
            }

            try { entry.Channel.Dispose(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Error disposing channel '{Path}'", entry.Channel.Path); }
        }

        _logger.LogInformation("StreamingCore stopped");
    }

    // ------------------------------------------------------------------
    // Channel registry
    // ------------------------------------------------------------------

    /// <summary>
    /// Получить (или создать) канал по пути. Канал будет существовать даже без
    /// продьюсера — это нормальный сценарий для RTSP DESCRIBE, который пришёл
    /// до того, как издатель опубликовал поток.
    /// </summary>
    public MediaChannel GetOrCreateChannel(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var entry = _channels.GetOrAdd(path, CreateEntry);
        return entry.Channel;
    }

    /// <summary>
    /// Найти канал, не создавая. Возвращает null, если такого канала нет.
    /// </summary>
    public MediaChannel? TryGetChannel(string path)
    {
        return _channels.TryGetValue(path, out var entry) ? entry.Channel : null;
    }

    /// <summary>
    /// Дождаться появления продьюсера на канале (треки опубликованы).
    /// Если канал ещё не существует — создаст его. Полезно для протокол-адаптеров,
    /// которые принимают подключение клиента и хотят сразу отдать ему SDP.
    /// </summary>
    public Task<MediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var channel = GetOrCreateChannel(path);
        if (channel.HasProducer)
            return Task.FromResult(channel);

        var tcs = new TaskCompletionSource<MediaChannel>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnReady(MediaChannel c) => tcs.TrySetResult(c);
        void OnClosed(MediaChannel c) => tcs.TrySetException(
            new InvalidOperationException($"Channel '{c.Path}' closed before producer attached."));

        channel.Ready += OnReady;
        channel.Closed += OnClosed;

        // Гонка: продьюсер мог появиться между проверкой и подпиской.
        if (channel.HasProducer)
        {
            tcs.TrySetResult(channel);
        }

        // Таймаут + отмена.
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        cts.Token.Register(() => tcs.TrySetCanceled(cts.Token));

        return tcs.Task.ContinueWith(t =>
        {
            channel.Ready -= OnReady;
            channel.Closed -= OnClosed;
            cts.Dispose();
            return t.GetAwaiter().GetResult();
        }, TaskScheduler.Default);
    }

    // ------------------------------------------------------------------
    // Producer attach
    // ------------------------------------------------------------------

    /// <summary>
    /// Привязать продьюсера к каналу. Запрещает второго продьюсера на том же пути.
    /// Возвращает канал, в который продьюсер уже стартовал.
    /// </summary>
    public async Task<MediaChannel> AttachProducerAsync(IMediaProducer producer, CancellationToken cancellationToken)
    {
        if (producer == null) throw new ArgumentNullException(nameof(producer));
        if (!_isRunning) throw new InvalidOperationException("StreamingCore is not running.");

        var entry = _channels.GetOrAdd(producer.Path, CreateEntry);

        // Захватываем «слот продьюсера» атомарно.
        var prev = Interlocked.CompareExchange(ref entry.Producer, producer, null);
        if (prev != null)
        {
            throw new InvalidOperationException(
                $"Channel '{producer.Path}' already has producer '{prev.GetType().Name}'. " +
                "Two simultaneous producers per path are not allowed.");
        }

        try
        {
            entry.Channel.InitializeTracks(producer.Tracks);
            await producer.StartAsync(entry.Channel, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Producer '{Type}' attached to channel '{Path}' with {Tracks} tracks",
                producer.GetType().Name, producer.Path, producer.Tracks.Count);

            return entry.Channel;
        }
        catch
        {
            // Откат: освобождаем слот.
            Interlocked.CompareExchange(ref entry.Producer, null, producer);
            throw;
        }
    }

    /// <summary>
    /// Отвязать продьюсера и удалить канал (со всеми подписчиками).
    /// </summary>
    public async Task DetachProducerAsync(IMediaProducer producer, CancellationToken cancellationToken)
    {
        if (producer == null) return;
        if (!_channels.TryGetValue(producer.Path, out var entry))
            return;

        if (!ReferenceEquals(entry.Producer, producer))
            return;

        try { await producer.StopAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogWarning(ex, "Producer '{Path}' StopAsync threw", producer.Path); }

        Interlocked.Exchange(ref entry.Producer, null);

        // Если на канале не осталось ни продьюсера, ни подписчиков — удаляем.
        if (entry.Channel.SubscriberCount == 0)
        {
            _channels.TryRemove(producer.Path, out _);
            entry.Channel.Dispose();
            _logger.LogInformation("Channel '{Path}' removed", producer.Path);
        }
        else
        {
            _logger.LogInformation(
                "Channel '{Path}' kept (still has {Subs} subscribers), producer detached",
                producer.Path, entry.Channel.SubscriberCount);
        }
    }

    // ------------------------------------------------------------------
    // Internals
    // ------------------------------------------------------------------

    private ChannelEntry CreateEntry(string path)
    {
        var logger = _loggerFactory.CreateLogger($"NtStreamer.Core.MediaChannel[{path}]");
        var ch = new MediaChannel(path, options: _channelOptions.Value, logger: logger);
        _logger.LogInformation("Channel '{Path}' created", path);
        return new ChannelEntry { Channel = ch };
    }

    public void Dispose()
    {
        try { StopAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        catch { /* ignore */ }
    }

    private sealed class ChannelEntry
    {
        public MediaChannel Channel = default!;
        // Доступ через Interlocked.* — это reference, поэтому ok.
        public IMediaProducer? Producer;
    }
}
