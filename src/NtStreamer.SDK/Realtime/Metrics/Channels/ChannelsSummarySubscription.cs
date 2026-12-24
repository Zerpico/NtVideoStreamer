using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

internal sealed class ChannelsSummarySubscription : MetricsRealtimeSubscription<MetricsUpdate<ChannelsSummaryResponse>>
{
    private readonly ChannelsSummarySubscriptionRequest _request;

    public ChannelsSummarySubscription(
        RealtimeHubConnectionSupervisor owner,
        ChannelsSummarySubscriptionRequest request,
        Action<MetricsUpdate<ChannelsSummaryResponse>> onUpdated,
        Action<RealtimeConnectionState>? onConnectionStateChanged,
        Action<Exception>? onError)
        : base(owner, request.SubscriptionId, onUpdated, onConnectionStateChanged, onError)
    {
        _request = request;
    }

    protected override Task<MetricsSubscriptionAck> SubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken) =>
        connection.InvokeAsync<MetricsSubscriptionAck>(nameof(IMetricChannelsHub.SubscribeSummary), _request, cancellationToken);

    protected override Task UnsubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IMetricChannelsHub.Unsubscribe), SubscriptionId, cancellationToken);

    protected override Guid? GetUpdateSubscriptionId(MetricsUpdate<ChannelsSummaryResponse> update) => update.SubscriptionId;

    protected override TimeSpan GetUpdateInterval(MetricsUpdate<ChannelsSummaryResponse> update) => update.Interval;
}
