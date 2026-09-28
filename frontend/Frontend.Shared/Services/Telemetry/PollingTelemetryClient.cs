using NtStreamer.SDK;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Services.Telemetry;

/// <summary>
/// Реализация <see cref="ITelemetryClient"/> на периодическом опросе REST.
/// Один общий цикл тикает, пока есть хоть одна подписка, и засыпает, когда подписок
/// нет. Несколько подписчиков на один канал делят один запрос (ref-counting).
/// </summary>
public sealed class PollingTelemetryClient : ITelemetryClient, IDisposable
{
    private const int IntervalMs = 2000;

    private readonly INtStreamerClient _client;
    private readonly object _gate = new();

    private readonly List<Subscription<ServerMetricsResponse>> _server = [];
    private readonly List<Subscription<SystemMetricsResponse>> _system = [];
    private readonly List<Subscription<IReadOnlyList<ChannelMetricsResponse>>> _channels = [];
    private readonly Dictionary<string, List<Subscription<ChannelMetricsResponse>>> _channel = new(StringComparer.Ordinal);

    private CancellationTokenSource? _cts;
    private bool _disposed;

    public PollingTelemetryClient(INtStreamerClient client) => _client = client;

    public ITelemetrySubscription<ServerMetricsResponse> Server => Subscribe(_server);

    public ITelemetrySubscription<SystemMetricsResponse> System => Subscribe(_system);

    public ITelemetrySubscription<IReadOnlyList<ChannelMetricsResponse>> Channels => Subscribe(_channels);

    public ITelemetrySubscription<ChannelMetricsResponse> Channel(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        List<Subscription<ChannelMetricsResponse>> list;
        lock (_gate)
        {
            if (!_channel.TryGetValue(path, out list!))
            {
                list = [];
                _channel[path] = list;
            }
        }

        return Subscribe(list);
    }

    private Subscription<T> Subscribe<T>(List<Subscription<T>> list) where T : class
    {
        var subscription = new Subscription<T>(removed => Remove(list, removed));
        lock (_gate)
        {
            list.Add(subscription);
        }

        EnsureRunning();
        return subscription;
    }

    private void Remove<T>(List<Subscription<T>> list, Subscription<T> subscription) where T : class
    {
        bool stopped;
        lock (_gate)
        {
            list.Remove(subscription);
            if (list.Count == 0 && typeof(T) == typeof(ChannelMetricsResponse))
            {
                // Пустой список канала убираем из словаря, чтобы он не рос.
                var key = _channel.FirstOrDefault(kv => ReferenceEquals(kv.Value, list)).Key;
                if (key != null)
                    _channel.Remove(key);
            }

            stopped = TotalSubscribersLocked() == 0;
        }

        if (stopped)
            StopLoop();
    }

    private int TotalSubscribersLocked()
    {
        var total = _server.Count + _system.Count + _channels.Count;
        foreach (var list in _channel.Values)
            total += list.Count;
        return total;
    }

    private void EnsureRunning()
    {
        lock (_gate)
        {
            if (_disposed || _cts != null)
                return;

            _cts = new CancellationTokenSource();
            _ = RunAsync(_cts.Token);
        }
    }

    private void StopLoop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
        }

        if (cts == null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await TickAsync(ct);

            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(IntervalMs));
            while (await timer.WaitForNextTickAsync(ct))
                await TickAsync(ct);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        List<Subscription<ServerMetricsResponse>> server;
        List<Subscription<SystemMetricsResponse>> system;
        List<Subscription<IReadOnlyList<ChannelMetricsResponse>>> channels;
        List<KeyValuePair<string, List<Subscription<ChannelMetricsResponse>>>> channel;

        lock (_gate)
        {
            server = [.. _server];
            system = [.. _system];
            channels = [.. _channels];
            channel = [.. _channel];
        }

        if (server.Count > 0)
            await PublishAsync(server, async () => await _client.GetServerMetricsAsync(ct));

        if (system.Count > 0)
            await PublishAsync(system, async () => await _client.GetSystemMetricsAsync(ct));

        if (channels.Count > 0)
            await PublishAsync(channels, async () => (await _client.GetServerMetricsAsync(ct)).Channels);

        foreach (var (path, subscribers) in channel)
        {
            if (subscribers.Count == 0)
                continue;

            await PublishAsync(subscribers, async () => await _client.GetChannelMetricsAsync(path, ct));
        }
    }

    private static async Task PublishAsync<T>(IReadOnlyList<Subscription<T>> subscribers, Func<Task<T?>> fetch)
        where T : class
    {
        try
        {
            var value = await fetch();
            if (value is null)
            {
                foreach (var subscriber in subscribers)
                    subscriber.MarkOffline();
                return;
            }

            foreach (var subscriber in subscribers)
                subscriber.Publish(value);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            foreach (var subscriber in subscribers)
                subscriber.MarkOffline();
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            _disposed = true;
            cts = _cts;
            _cts = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        cts?.Dispose();
    }

    /// <summary>Подписка-дескриптор: хранит последний снапшот и раздаёт событие.</summary>
    private sealed class Subscription<T> : ITelemetrySubscription<T> where T : class
    {
        private readonly Action<Subscription<T>> _onDispose;
        private readonly HashSet<Action<T>> _handlers = [];
        private bool _disposed;

        public Subscription(Action<Subscription<T>> onDispose) => _onDispose = onDispose;

        public T? Current { get; private set; }

        public TelemetryState State { get; private set; } = TelemetryState.Idle;

        public event Action<T>? Updated
        {
            add { if (value != null) _handlers.Add(value); }
            remove { if (value != null) _handlers.Remove(value); }
        }

        public void Publish(T value)
        {
            if (_disposed)
                return;

            Current = value;
            State = TelemetryState.Live;

            foreach (var handler in _handlers.ToArray())
                handler(value);
        }

        public void MarkOffline()
        {
            if (!_disposed)
                State = TelemetryState.Offline;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _handlers.Clear();
            _onDispose(this);
        }
    }
}
