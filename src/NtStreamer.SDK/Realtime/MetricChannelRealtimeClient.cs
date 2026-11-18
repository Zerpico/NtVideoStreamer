using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

/// <summary>Подписки на сводные и подробные метрики каналов.</summary>
public sealed class MetricChannelRealtimeClient : IDisposable, IAsyncDisposable
{
    private readonly RealtimeHubConnectionSupervisor _supervisor;

    public MetricChannelRealtimeClient(Uri baseAddress)
        : this(baseAddress, uri => new SignalRRealtimeHubConnection(uri), RealtimeHubConnectionSupervisor.GetRetryDelay)
    {
    }

    internal MetricChannelRealtimeClient(
        Uri baseAddress,
        Func<Uri, IRealtimeHubConnection> connectionFactory,
        Func<long, TimeSpan?> retryDelay)
    {
        Uri hubUri = RealtimeHubUri.Resolve(baseAddress, RealtimeRoutes.MetricChannels);
        _supervisor = new RealtimeHubConnectionSupervisor(
            () => connectionFactory(hubUri),
            ConfigureConnection,
            retryDelay);
    }

    /// <summary>Подписаться на агрегированную сводку всех каналов.</summary>
    public Task<IDisposable> SubscribeSummaryAsync(
        Action<MetricsUpdate<ChannelsSummaryResponse>> onUpdated,
        TimeSpan? interval = null,
        Action<RealtimeConnectionState>? onConnectionStateChanged = null,
        Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(onUpdated);
        MetricsRealtimeLimits.ValidateInterval(interval);
        var request = new ChannelsSummarySubscriptionRequest
        {
            SubscriptionId = Guid.NewGuid(),
            Interval = interval
        };

        return _supervisor.Subscribe(new ChannelsSummarySubscription(
            _supervisor,
            request,
            onUpdated,
            onConnectionStateChanged,
            onError));
    }

    /// <summary>Подписаться на подробные метрики одного канала.</summary>
    public Task<IDisposable> SubscribeDetailAsync(
        string channelPath,
        Action<ChannelDetailMetricsUpdate> onUpdated,
        bool includeSubscribers = false,
        TimeSpan? interval = null,
        Action<RealtimeConnectionState>? onConnectionStateChanged = null,
        Action<Exception>? onError = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelPath);
        ArgumentNullException.ThrowIfNull(onUpdated);
        MetricsRealtimeLimits.ValidateInterval(interval);
        var request = new ChannelDetailSubscriptionRequest
        {
            SubscriptionId = Guid.NewGuid(),
            ChannelPath = channelPath,
            IncludeSubscribers = includeSubscribers,
            Interval = interval
        };

        return _supervisor.Subscribe(new ChannelDetailSubscription(
            _supervisor,
            request,
            onUpdated,
            onConnectionStateChanged,
            onError));
    }

    private void ConfigureConnection(RealtimeHubConnectionSupervisor supervisor, IRealtimeHubConnection connection)
    {
        connection.On<MetricsUpdate<ChannelsSummaryResponse>>(
            nameof(IMetricChannelsClient.ChannelsSummaryUpdated), update => supervisor.Dispatch(connection, update));
        connection.On<ChannelDetailMetricsUpdate>(
            nameof(IMetricChannelsClient.ChannelDetailUpdated), update => supervisor.Dispatch(connection, update));
    }

    public ValueTask DisposeAsync() => _supervisor.DisposeAsync();

    public void Dispose() => _supervisor.Dispose();
}
