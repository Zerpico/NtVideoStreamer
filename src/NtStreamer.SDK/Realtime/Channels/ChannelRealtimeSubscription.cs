namespace NtStreamer.SDK.Realtime;

internal sealed class ChannelRealtimeSubscription : IRealtimeHubSubscription
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly RealtimeHubConnectionSupervisor _owner;
    private readonly Action<ChannelChangedEvent> _onChanged;
    private readonly Action? _onReconnected;
    private IRealtimeHubConnection? _connection;
    private bool _subscribed;
    private int _disposed;

    public ChannelRealtimeSubscription(
        RealtimeHubConnectionSupervisor owner,
        Action<ChannelChangedEvent> onChanged,
        Action? onReconnected)
    {
        _owner = owner;
        SubscriptionId = Guid.NewGuid();
        _onChanged = onChanged;
        _onReconnected = onReconnected;
    }

    public Guid SubscriptionId { get; }

    public CancellationToken LifetimeToken => _lifetime.Token;

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public bool IsSubscribedOn(IRealtimeHubConnection connection)
    {
        lock (_gate)
            return _subscribed && ReferenceEquals(_connection, connection);
    }

    public bool BeginSubscribe(IRealtimeHubConnection connection)
    {
        lock (_gate)
        {
            if (IsDisposed)
                return false;
            _connection = connection;
            _subscribed = false;
            return true;
        }
    }

    public void Suspend(IRealtimeHubConnection connection)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, connection))
                return;
            _connection = null;
            _subscribed = false;
        }
    }

    public Task RegisterAsync(IRealtimeHubConnection connection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!BeginSubscribe(connection))
            return Task.CompletedTask;
        lock (_gate)
        {
            if (!IsDisposed && ReferenceEquals(_connection, connection))
                _subscribed = true;
        }
        return Task.CompletedTask;
    }

    public Task UnsubscribeAsync(IRealtimeHubConnection connection, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public void DispatchUpdate<TUpdate>(IRealtimeHubConnection connection, TUpdate update)
        where TUpdate : notnull
    {
        if (update is not ChannelChangedEvent change)
            return;

        Action<ChannelChangedEvent>? callback;
        lock (_gate)
        {
            if (IsDisposed || !_subscribed || !ReferenceEquals(_connection, connection))
                return;
            callback = _onChanged;
        }

        try
        {
            callback(change);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Channel change handler failed: {exception}");
        }
    }

    public void NotifyState(RealtimeConnectionState state)
    {
    }

    public void NotifyError(Exception exception) =>
        System.Diagnostics.Trace.TraceWarning($"SignalR channels connection error: {exception}");

    public void NotifyReconnected()
    {
        if (IsDisposed || _onReconnected is null)
            return;
        try
        {
            _onReconnected();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Channel reconnect handler failed: {exception}");
        }
    }

    public void Detach()
    {
        Interlocked.Exchange(ref _disposed, 1);
        _lifetime.Cancel();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _lifetime.Cancel();
        _owner.Unsubscribe(this);
    }
}
