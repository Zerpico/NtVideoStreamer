namespace NtStreamer.SDK.Realtime;

internal interface IRealtimeHubSubscription : IDisposable
{
    Guid SubscriptionId { get; }
    CancellationToken LifetimeToken { get; }
    bool IsDisposed { get; }
    bool IsSubscribedOn(IRealtimeHubConnection connection);
    Task RegisterAsync(IRealtimeHubConnection connection, CancellationToken cancellationToken);
    Task UnsubscribeAsync(IRealtimeHubConnection connection, CancellationToken cancellationToken);
    void Suspend(IRealtimeHubConnection connection);
    void DispatchUpdate<TUpdate>(IRealtimeHubConnection connection, TUpdate update) where TUpdate : notnull;
    void NotifyState(RealtimeConnectionState state);
    void NotifyError(Exception exception);
    void NotifyReconnected();
    void Detach();
}
