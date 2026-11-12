using System.Diagnostics;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.SDK.Realtime;

/// <summary>
/// Realtime-транспорт каналов: одно соединение на клиент, пока жива хотя бы одна подписка.
/// Колбэки вызываются в потоке транспорта; маршалинг в UI — задача слоя выше.
/// </summary>
public sealed class RealtimeClient
{
    private readonly Uri _hubUri;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly object _gate = new();
    private readonly List<RealtimeSubscription> _subscriptions = [];

    private HubConnection? _connection;
    private bool _disposed;

    public RealtimeClient(Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);

        string address = baseAddress.AbsoluteUri;
        if (!address.EndsWith('/'))
            address += "/";

        _hubUri = new Uri(new Uri(address), RealtimeRoutes.Channels.TrimStart('/'));
    }

    public async Task<IDisposable> SubscribeChannelsAsync(
        Action<ChannelChangedEvent> onChanged,
        Action? onReconnected = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var subscription = new RealtimeSubscription(this, onChanged, onReconnected);
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        try
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            subscription.Dispose();
            throw;
        }
        catch (Exception e)
        {
            // Снимок уже получен по REST; realtime попробует подключиться при следующей подписке.
            Trace.TraceWarning($"SignalR channels connection failed: {e}");
        }

        return subscription;
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        await _connectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            HubConnection connection = _connection ??= CreateConnection();

            if (connection.State is HubConnectionState.Connected
                or HubConnectionState.Connecting
                or HubConnectionState.Reconnecting)
            {
                return;
            }

            try
            {
                await connection.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_connection, connection))
                        _connection = null;
                }

                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _connectGate.Release();
        }
    }

    private HubConnection CreateConnection()
    {
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(_hubUri)
            .AddJsonProtocol(options => NtStreamerJsonOptions.Configure(options.PayloadSerializerOptions))
            .WithAutomaticReconnect(new RealtimeRetryPolicy())
            .Build();

        connection.On<ChannelChangedEvent>(
            nameof(IChannelsClient.ChannelChanged),
            change => DispatchChanged(change));

        connection.Reconnected += _ =>
        {
            DispatchReconnected();
            return Task.CompletedTask;
        };

        connection.Closed += _ =>
        {
            bool orphan;
            lock (_gate)
            {
                orphan = ReferenceEquals(_connection, connection);
                if (orphan)
                    _connection = null;
            }

            // Соединение закрылось само (например, кончились попытки): освобождаем транспорт.
            if (orphan)
                connection.DisposeAsync();

            return Task.CompletedTask;
        };

        return connection;
    }

    private void DispatchChanged(ChannelChangedEvent change)
    {
        foreach (RealtimeSubscription subscription in Snapshot())
        {
            try
            {
                subscription.OnChanged(change);
            }
            catch (Exception e)
            {
                Trace.TraceError($"Channel change handler failed: {e}");
            }
        }
    }

    private void DispatchReconnected()
    {
        foreach (RealtimeSubscription subscription in Snapshot())
        {
            try
            {
                subscription.OnReconnected?.Invoke();
            }
            catch (Exception e)
            {
                Trace.TraceError($"Channel reconnect handler failed: {e}");
            }
        }
    }

    private RealtimeSubscription[] Snapshot()
    {
        lock (_gate)
        {
            return _subscriptions.ToArray();
        }
    }

    internal void Unsubscribe(RealtimeSubscription subscription)
    {
        bool empty;
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
            empty = _subscriptions.Count == 0;
        }

        if (empty)
            _ = StopAsync();
    }

    private async Task StopAsync()
    {
        HubConnection? connection;
        lock (_gate)
        {
            connection = _connection;
            _connection = null;
        }

        if (connection is null)
            return;

        try
        {
            await connection.StopAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Trace.TraceWarning($"SignalR channels stop failed: {e}");
        }

        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Trace.TraceWarning($"SignalR channels dispose failed: {e}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        lock (_gate)
        {
            _subscriptions.Clear();
        }

        await StopAsync().ConfigureAwait(false);
    }

    public void Dispose() => _ = DisposeAsync();
}
