namespace NtStreamer.SDK.Realtime;

/// <summary>
/// Подписки на изменения каналов. Колбэки вызываются в потоке транспорта;
/// UI-маршалинг остаётся задачей вызывающего кода.
/// </summary>
public sealed class ChannelRealtimeClient : IDisposable, IAsyncDisposable
{
    private readonly RealtimeHubConnectionSupervisor _supervisor;

    public ChannelRealtimeClient(Uri baseAddress)
        : this(baseAddress, uri => new SignalRRealtimeHubConnection(uri), RealtimeHubConnectionSupervisor.GetRetryDelay)
    {
    }

    internal ChannelRealtimeClient(
        Uri baseAddress,
        Func<Uri, IRealtimeHubConnection> connectionFactory,
        Func<long, TimeSpan?> retryDelay)
    {
        Uri hubUri = RealtimeHubUri.Resolve(baseAddress, RealtimeRoutes.Channels);
        _supervisor = new RealtimeHubConnectionSupervisor(
            () => connectionFactory(hubUri),
            ConfigureConnection,
            retryDelay);
    }

    public Task<IDisposable> SubscribeAsync(
        Action<ChannelChangedEvent> onChanged,
        Action? onReconnected = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        cancellationToken.ThrowIfCancellationRequested();
        return _supervisor.Subscribe(new ChannelRealtimeSubscription(_supervisor, onChanged, onReconnected));
    }

    private static void ConfigureConnection(
        RealtimeHubConnectionSupervisor supervisor,
        IRealtimeHubConnection connection)
    {
        connection.On<ChannelChangedEvent>(
            nameof(IChannelsClient.ChannelChanged), change => supervisor.Dispatch(connection, change));
    }

    public ValueTask DisposeAsync() => _supervisor.DisposeAsync();

    public void Dispose() => _supervisor.Dispose();
}
