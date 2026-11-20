using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

internal sealed class SystemMetricsSubscription : MetricsRealtimeSubscription<MetricsUpdate<SystemMetricsResponse>>
{
    private readonly SystemMetricsSubscriptionRequest _request;

    public SystemMetricsSubscription(
        RealtimeHubConnectionSupervisor owner,
        SystemMetricsSubscriptionRequest request,
        Action<MetricsUpdate<SystemMetricsResponse>> onUpdated,
        Action<RealtimeConnectionState>? onConnectionStateChanged,
        Action<Exception>? onError)
        : base(owner, request.SubscriptionId, onUpdated, onConnectionStateChanged, onError)
    {
        _request = request;
    }

    protected override Task<MetricsSubscriptionAck> SubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken) =>
        connection.InvokeAsync<MetricsSubscriptionAck>(nameof(IMetricSystemHub.Subscribe), _request, cancellationToken);

    protected override Task UnsubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IMetricSystemHub.Unsubscribe), SubscriptionId, cancellationToken);

    protected override Guid? GetUpdateSubscriptionId(MetricsUpdate<SystemMetricsResponse> update) => update.SubscriptionId;

    protected override TimeSpan GetUpdateInterval(MetricsUpdate<SystemMetricsResponse> update) => update.Interval;
}
