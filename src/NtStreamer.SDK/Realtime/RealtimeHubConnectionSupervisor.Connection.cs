using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace NtStreamer.SDK.Realtime;

internal sealed partial class RealtimeHubConnectionSupervisor
{
    private async Task EnsureSubscribedAsync(
        IRealtimeHubSubscription subscription,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            IRealtimeHubConnection connection = await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (subscription.IsDisposed)
                    throw new OperationCanceledException(cancellationToken);

                if (!IsCurrentConnection(connection) || GetState() != RealtimeConnectionState.Connected)
                    continue;

                if (subscription.IsSubscribedOn(connection))
                    return;

                await SubscribeOnConnectionAsync(connection, subscription, cancellationToken).ConfigureAwait(false);
                if (subscription.IsDisposed)
                    throw new OperationCanceledException(cancellationToken);
                return;
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }
    }

    private async Task<IRealtimeHubConnection> EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        long retryCount = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!HasSubscriptions())
                throw new OperationCanceledException("There are no active metrics subscriptions.", cancellationToken);

            Task? waitForState = null;
            TimeSpan? waitBeforeRetry = null;
            IRealtimeHubConnection? connected = null;

            await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                IRealtimeHubConnection connection;
                lock (_gate)
                    connection = _connection ??= CreateConnection();

                HubConnectionState connectionState = connection.State;
                if (connectionState == HubConnectionState.Connected
                    && GetState() == RealtimeConnectionState.Connected)
                {
                    connected = connection;
                }
                else if (connectionState is HubConnectionState.Connecting or HubConnectionState.Reconnecting
                         || GetState() is RealtimeConnectionState.Connecting or RealtimeConnectionState.Reconnecting)
                {
                    waitForState = GetStateSignal();
                }
                else
                {
                    SetState(RealtimeConnectionState.Connecting);
                    try
                    {
                        await connection.StartAsync(cancellationToken).ConfigureAwait(false);
                        SetState(RealtimeConnectionState.Connected);
                        connected = connection;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        await DiscardConnectionAsync(connection).ConfigureAwait(false);
                        throw;
                    }
                    catch (Exception exception)
                    {
                        ReportError(exception);
                        await DiscardConnectionAsync(connection).ConfigureAwait(false);
                        waitBeforeRetry = _retryDelay(retryCount++);
                        if (waitBeforeRetry is null)
                            throw;
                    }
                }
            }
            finally
            {
                _lifecycleGate.Release();
            }

            if (connected is not null)
                return connected;

            if (waitForState is not null)
                await waitForState.WaitAsync(cancellationToken).ConfigureAwait(false);
            else if (waitBeforeRetry is { } delay)
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SubscribeOnConnectionAsync(
        IRealtimeHubConnection connection,
        IRealtimeHubSubscription subscription,
        CancellationToken cancellationToken)
    {
        await subscription.RegisterAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    private IRealtimeHubConnection CreateConnection()
    {
        IRealtimeHubConnection connection = _connectionFactory();
        _configureConnection(this, connection);
        connection.Reconnecting += exception => OnReconnecting(connection, exception);
        connection.Reconnected += connectionId => OnReconnectedAsync(connection, connectionId);
        connection.Closed += exception => OnClosed(connection, exception);
        return connection;
    }

    private Task OnReconnecting(IRealtimeHubConnection connection, Exception? exception)
    {
        if (exception is not null)
            ReportError(exception);
        if (!IsCurrentConnection(connection))
            return Task.CompletedTask;

        SetState(RealtimeConnectionState.Reconnecting);
        foreach (IRealtimeHubSubscription subscription in Snapshot())
            subscription.Suspend(connection);
        return Task.CompletedTask;
    }

    private async Task OnReconnectedAsync(IRealtimeHubConnection connection, string? connectionId)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsCurrentConnection(connection) || _disposed)
                return;

            IRealtimeHubSubscription[] subscriptions = Snapshot();
            foreach (IRealtimeHubSubscription subscription in subscriptions)
            {
                if (subscription.IsDisposed)
                    continue;
                try
                {
                    await SubscribeOnConnectionAsync(connection, subscription, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    subscription.NotifyError(exception);
                    if (exception is HubException)
                        subscription.Dispose();
                }
            }
            foreach (IRealtimeHubSubscription subscription in subscriptions)
                subscription.NotifyReconnected();
            SetState(RealtimeConnectionState.Connected);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private Task OnClosed(IRealtimeHubConnection connection, Exception? exception)
    {
        bool restart;
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, connection))
                return Task.CompletedTask;
            _connection = null;
            restart = !_disposed && _subscriptions.Count > 0;
        }

        SetState(RealtimeConnectionState.Disconnected);
        _ = connection.DisposeAsync();
        if (restart)
            _ = RetryAfterCloseAsync(exception);
        return Task.CompletedTask;
    }

    private async Task RetryAfterCloseAsync(Exception? closeException)
    {
        if (closeException is not null)
            ReportError(closeException);
        try
        {
            foreach (IRealtimeHubSubscription subscription in Snapshot())
                if (!subscription.IsDisposed)
                    await EnsureSubscribedAsync(subscription, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (!_disposed && HasSubscriptions())
                ReportError(exception);
        }
    }

    internal void Dispatch<T>(IRealtimeHubConnection connection, T update) where T : notnull
    {
        foreach (IRealtimeHubSubscription subscription in Snapshot())
            subscription.DispatchUpdate(connection, update);
    }
}
