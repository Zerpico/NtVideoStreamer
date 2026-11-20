using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

/// <summary>Общий lifecycle метрик-подписки с типизированным payload.</summary>
internal abstract class MetricsRealtimeSubscription<TUpdate> : IRealtimeHubSubscription
    where TUpdate : class
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly RealtimeHubConnectionSupervisor _owner;
    private readonly Action<TUpdate> _onUpdated;
    private readonly Action<RealtimeConnectionState>? _onConnectionStateChanged;
    private readonly Action<Exception>? _onError;
    private IRealtimeHubConnection? _connection;
    private TUpdate? _pendingUpdate;
    private TimeSpan? _effectiveInterval;
    private bool _subscribed;
    private int _disposed;

    protected MetricsRealtimeSubscription(
        RealtimeHubConnectionSupervisor owner,
        Guid subscriptionId,
        Action<TUpdate> onUpdated,
        Action<RealtimeConnectionState>? onConnectionStateChanged,
        Action<Exception>? onError)
    {
        _owner = owner;
        SubscriptionId = subscriptionId;
        _onUpdated = onUpdated;
        _onConnectionStateChanged = onConnectionStateChanged;
        _onError = onError;
    }

    public Guid SubscriptionId { get; }

    public CancellationToken LifetimeToken => _lifetime.Token;

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    protected abstract Task<MetricsSubscriptionAck> SubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken);

    protected abstract Task UnsubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken);

    protected abstract Guid? GetUpdateSubscriptionId(TUpdate update);

    protected abstract TimeSpan GetUpdateInterval(TUpdate update);

    protected virtual bool MatchesUpdate(TUpdate update) => true;

    protected virtual void OnReconnected()
    {
    }

    public async Task RegisterAsync(IRealtimeHubConnection connection, CancellationToken cancellationToken)
    {
        if (!BeginSubscribe(connection))
            return;

        try
        {
            MetricsSubscriptionAck ack = await SubscribeCoreAsync(connection, cancellationToken).ConfigureAwait(false);
            if (ack.SubscriptionId != SubscriptionId)
                throw new InvalidDataException("Metrics hub returned an acknowledgement for another subscription.");
            MarkSubscribed(connection, ack.Interval);
        }
        catch
        {
            Suspend(connection);
            throw;
        }
    }

    public Task UnsubscribeAsync(IRealtimeHubConnection connection, CancellationToken cancellationToken) =>
        UnsubscribeCoreAsync(connection, cancellationToken);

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
            _effectiveInterval = null;
            _pendingUpdate = null;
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
            _effectiveInterval = null;
            _pendingUpdate = null;
        }
    }

    private void MarkSubscribed(IRealtimeHubConnection connection, TimeSpan interval)
    {
        TUpdate? pending;
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, connection))
                return;
            _effectiveInterval = interval;
            _subscribed = true;
            pending = _pendingUpdate;
            _pendingUpdate = null;
        }

        if (!IsDisposed && pending is not null && Matches(pending, interval))
            Dispatch(pending);
    }

    public void DispatchUpdate<TEvent>(IRealtimeHubConnection connection, TEvent update)
        where TEvent : notnull
    {
        if (update is not TUpdate typed)
            return;

        bool dispatch;
        lock (_gate)
        {
            if (IsDisposed || !ReferenceEquals(_connection, connection) || !Matches(typed))
                return;

            if (!_subscribed)
            {
                _pendingUpdate = typed;
                return;
            }

            dispatch = GetUpdateInterval(typed) == _effectiveInterval;
        }

        if (dispatch)
            Dispatch(typed);
    }

    public void NotifyState(RealtimeConnectionState state)
    {
        if (IsDisposed || _onConnectionStateChanged is null)
            return;
        try
        {
            _onConnectionStateChanged(state);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Metrics connection state handler failed: {exception}");
        }
    }

    public void NotifyError(Exception exception)
    {
        if (IsDisposed)
            return;
        if (_onError is null)
        {
            System.Diagnostics.Trace.TraceWarning($"Metrics subscription error: {exception}");
            return;
        }

        try
        {
            _onError(exception);
        }
        catch (Exception callbackException)
        {
            System.Diagnostics.Trace.TraceError($"Metrics error handler failed: {callbackException}");
        }
    }

    public void NotifyReconnected()
    {
        if (IsDisposed)
            return;
        try
        {
            OnReconnected();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Metrics reconnect handler failed: {exception}");
        }
    }

    public void Detach()
    {
        Interlocked.Exchange(ref _disposed, 1);
        _lifetime.Cancel();
    }

    private bool Matches(TUpdate update)
    {
        Guid? targetId = GetUpdateSubscriptionId(update);
        return (!targetId.HasValue || targetId.Value == SubscriptionId) && MatchesUpdate(update);
    }

    private bool Matches(TUpdate update, TimeSpan interval) =>
        Matches(update) && GetUpdateInterval(update) == interval;

    private void Dispatch(TUpdate update)
    {
        try
        {
            _onUpdated(update);
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Metrics update handler failed: {exception}");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _lifetime.Cancel();
        _owner.Unsubscribe(this);
    }
}
