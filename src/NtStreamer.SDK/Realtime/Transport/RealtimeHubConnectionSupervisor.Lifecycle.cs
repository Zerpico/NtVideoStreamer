using System.Diagnostics;
using Microsoft.AspNetCore.SignalR.Client;

namespace NtStreamer.SDK.Realtime;

internal sealed partial class RealtimeHubConnectionSupervisor
{
    internal void Unsubscribe(IRealtimeHubSubscription subscription)
    {
        lock (_gate)
            _subscriptions.Remove(subscription);
        _ = CleanupSubscriptionAsync(subscription);
    }

    private async Task CleanupSubscriptionAsync(IRealtimeHubSubscription subscription)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            IRealtimeHubConnection? connection;
            bool noSubscriptions;
            lock (_gate)
            {
                connection = _connection;
                noSubscriptions = _subscriptions.Count == 0;
            }

            if (connection is not null && connection.State == HubConnectionState.Connected
                && subscription.IsSubscribedOn(connection))
            {
                try
                {
                    await subscription.UnsubscribeAsync(connection, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Trace.TraceWarning($"Metrics unsubscribe failed: {exception}");
                }
            }

            if (!noSubscriptions)
                return;

            lock (_gate)
            {
                if (_subscriptions.Count != 0 || !ReferenceEquals(_connection, connection))
                    return;
                _connection = null;
            }
            SetState(RealtimeConnectionState.Disconnected);
            await StopAndDisposeAsync(connection).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task DiscardConnectionAsync(IRealtimeHubConnection connection)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_connection, connection))
                _connection = null;
        }
        SetState(RealtimeConnectionState.Disconnected);
        await StopAndDisposeAsync(connection).ConfigureAwait(false);
    }

    private static async Task StopAndDisposeAsync(IRealtimeHubConnection? connection)
    {
        if (connection is null)
            return;
        try
        {
            await connection.StopAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Trace.TraceWarning($"Metrics connection stop failed: {exception}");
        }
        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Trace.TraceWarning($"Metrics connection dispose failed: {exception}");
        }
    }

    private IRealtimeHubSubscription[] Snapshot()
    {
        lock (_gate)
            return _subscriptions.Where(subscription => !subscription.IsDisposed).ToArray();
    }

    private bool HasSubscriptions()
    {
        lock (_gate)
            return !_disposed && _subscriptions.Any(subscription => !subscription.IsDisposed);
    }

    private bool IsCurrentConnection(IRealtimeHubConnection connection)
    {
        lock (_gate)
            return ReferenceEquals(_connection, connection);
    }

    private RealtimeConnectionState GetState()
    {
        lock (_gate)
            return _state;
    }

    private Task GetStateSignal()
    {
        lock (_gate)
            return _stateChanged.Task;
    }

    private void SetState(RealtimeConnectionState state)
    {
        IRealtimeHubSubscription[] subscriptions;
        TaskCompletionSource signal;
        lock (_gate)
        {
            if (_state == state)
                return;
            _state = state;
            subscriptions = _subscriptions.Where(subscription => !subscription.IsDisposed).ToArray();
            signal = _stateChanged;
            _stateChanged = NewSignal();
        }

        signal.TrySetResult();
        foreach (IRealtimeHubSubscription subscription in subscriptions)
            subscription.NotifyState(state);
    }

    private void ReportError(Exception exception)
    {
        foreach (IRealtimeHubSubscription subscription in Snapshot())
            subscription.NotifyError(exception);
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static TimeSpan? GetRetryDelay(long retryCount) =>
        new RealtimeRetryPolicy().NextRetryDelay(new RetryContext { PreviousRetryCount = retryCount });

    public async ValueTask DisposeAsync()
    {
        IRealtimeHubConnection? connection;
        IRealtimeHubSubscription[] subscriptions;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            subscriptions = _subscriptions.ToArray();
            _subscriptions.Clear();
            connection = _connection;
            _connection = null;
        }
        foreach (IRealtimeHubSubscription subscription in subscriptions)
            subscription.Detach();

        SetState(RealtimeConnectionState.Disconnected);
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopAndDisposeAsync(connection).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public void Dispose()
    {
        try
        {
            if (!DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)))
                Trace.TraceWarning("Realtime supervisor dispose timed out");
        }
        catch (AggregateException exception)
        {
            Trace.TraceWarning($"Realtime supervisor dispose failed: {exception.GetBaseException()}");
        }
    }
}
