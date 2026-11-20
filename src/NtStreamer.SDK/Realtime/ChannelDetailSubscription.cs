using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.SDK.Realtime;

internal sealed class ChannelDetailSubscription : MetricsRealtimeSubscription<ChannelDetailMetricsUpdate>
{
    private readonly ChannelDetailSubscriptionRequest _request;

    public ChannelDetailSubscription(
        RealtimeHubConnectionSupervisor owner,
        ChannelDetailSubscriptionRequest request,
        Action<ChannelDetailMetricsUpdate> onUpdated,
        Action<RealtimeConnectionState>? onConnectionStateChanged,
        Action<Exception>? onError)
        : base(owner, request.SubscriptionId, onUpdated, onConnectionStateChanged, onError)
    {
        _request = request;
    }

    protected override Task<MetricsSubscriptionAck> SubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken) =>
        connection.InvokeAsync<MetricsSubscriptionAck>(nameof(IMetricChannelsHub.SubscribeDetail), _request, cancellationToken);

    protected override Task UnsubscribeCoreAsync(
        IRealtimeHubConnection connection,
        CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IMetricChannelsHub.Unsubscribe), SubscriptionId, cancellationToken);

    protected override Guid? GetUpdateSubscriptionId(ChannelDetailMetricsUpdate update) => update.SubscriptionId;

    protected override TimeSpan GetUpdateInterval(ChannelDetailMetricsUpdate update) => update.Interval;

    protected override bool MatchesUpdate(ChannelDetailMetricsUpdate update) =>
        update.IncludeSubscribers == _request.IncludeSubscribers
        && string.Equals(update.Data.ChannelPath, _request.ChannelPath, StringComparison.OrdinalIgnoreCase);
}
