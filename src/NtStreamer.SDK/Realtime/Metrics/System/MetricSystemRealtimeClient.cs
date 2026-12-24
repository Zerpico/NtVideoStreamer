using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

/// <summary>Подписка на системные метрики сервера.</summary>
public sealed class MetricSystemRealtimeClient : IDisposable, IAsyncDisposable
{
    private readonly RealtimeHubConnectionSupervisor _supervisor;

    public MetricSystemRealtimeClient(Uri baseAddress)
        : this(baseAddress, uri => new SignalRRealtimeHubConnection(uri), RealtimeHubConnectionSupervisor.GetRetryDelay)
    {
    }

    internal MetricSystemRealtimeClient(
        Uri baseAddress,
        Func<Uri, IRealtimeHubConnection> connectionFactory,
        Func<long, TimeSpan?> retryDelay)
    {
        Uri hubUri = RealtimeHubUri.Resolve(baseAddress, RealtimeRoutes.MetricSystem);
        _supervisor = new RealtimeHubConnectionSupervisor(
            () => connectionFactory(hubUri),
            ConfigureConnection,
            retryDelay);
    }

    public Task<IDisposable> SubscribeAsync(
        Action<MetricsUpdate<SystemMetricsResponse>> onUpdated,
        TimeSpan? interval = null,
        Action<RealtimeConnectionState>? onConnectionStateChanged = null,
        Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(onUpdated);
        MetricsRealtimeLimits.ValidateInterval(interval);
        var request = new SystemMetricsSubscriptionRequest
        {
            SubscriptionId = Guid.NewGuid(),
            Interval = interval
        };

        return _supervisor.Subscribe(new SystemMetricsSubscription(
            _supervisor,
            request,
            onUpdated,
            onConnectionStateChanged,
            onError));
    }

    private static void ConfigureConnection(
        RealtimeHubConnectionSupervisor supervisor,
        IRealtimeHubConnection connection)
    {
        connection.On<MetricsUpdate<SystemMetricsResponse>>(
            nameof(IMetricSystemClient.SystemMetricsUpdated), update => supervisor.Dispatch(connection, update));
    }

    public ValueTask DisposeAsync() => _supervisor.DisposeAsync();

    public void Dispose() => _supervisor.Dispose();
}
