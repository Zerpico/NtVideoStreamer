using Microsoft.AspNetCore.SignalR;

namespace NtStreamer.SDK.Realtime;

/// <summary>Управляет подключением, переподключением и жизненным циклом активных подписок одного SignalR hub.</summary>
internal sealed partial class RealtimeHubConnectionSupervisor : IDisposable, IAsyncDisposable
{
    private readonly Func<IRealtimeHubConnection> _connectionFactory;
    private readonly Action<RealtimeHubConnectionSupervisor, IRealtimeHubConnection> _configureConnection;
    private readonly Func<long, TimeSpan?> _retryDelay;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _gate = new();
    private readonly List<IRealtimeHubSubscription> _subscriptions = [];

    private TaskCompletionSource _stateChanged = NewSignal();
    private IRealtimeHubConnection? _connection;
    private RealtimeConnectionState _state = RealtimeConnectionState.Disconnected;
    private bool _disposed;

    public RealtimeHubConnectionSupervisor(
        Func<IRealtimeHubConnection> connectionFactory,
        Action<RealtimeHubConnectionSupervisor, IRealtimeHubConnection> configureConnection,
        Func<long, TimeSpan?> retryDelay)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(configureConnection);
        ArgumentNullException.ThrowIfNull(retryDelay);
        _connectionFactory = connectionFactory;
        _configureConnection = configureConnection;
        _retryDelay = retryDelay;
    }

    internal Task<IDisposable> Subscribe(IRealtimeHubSubscription subscription)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _subscriptions.Add(subscription);
        }

        subscription.NotifyState(GetState());
        _ = RunSubscriptionAsync(subscription);
        return Task.FromResult<IDisposable>(subscription);
    }

    private async Task RunSubscriptionAsync(IRealtimeHubSubscription subscription)
    {
        long retryCount = 0;
        while (!subscription.IsDisposed)
        {
            try
            {
                await EnsureSubscribedAsync(subscription, subscription.LifetimeToken).ConfigureAwait(false);
                return;
            }
            catch (HubException exception)
            {
                subscription.NotifyError(exception);
                subscription.Dispose();
                return;
            }
            catch (OperationCanceledException) when (subscription.IsDisposed || !HasSubscriptions())
            {
                return;
            }
            catch (Exception exception)
            {
                subscription.NotifyError(exception);
                TimeSpan? delay = _retryDelay(retryCount++);
                if (delay is null)
                    return;
                try
                {
                    await Task.Delay(delay.Value, subscription.LifetimeToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
