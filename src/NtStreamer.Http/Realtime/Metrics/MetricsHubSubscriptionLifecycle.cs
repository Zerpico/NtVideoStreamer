using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Services.Metrics;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Realtime;

internal static class MetricsHubSubscriptionLifecycle
{
    public static TimeSpan ResolveInterval(TimeSpan? requested, IOptions<RealtimeConfig> config)
    {
        try
        {
            return MetricsSubscriptionPolicy.ResolveInterval(requested, config.Value.MetricsDefaultInterval);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw Reject(MetricsRealtimeErrorCodes.InvalidInterval,
                $"Интервал должен быть от {MetricsRealtimeLimits.MinimumInterval.TotalSeconds:0} до " +
                $"{MetricsRealtimeLimits.MaximumInterval.TotalSeconds:0} секунд.");
        }
    }

    public static async Task<MetricsSubscriptionAck> SubscribeAsync(
        MetricsSubscriptionRegistry registry,
        IGroupManager groups,
        string connectionId,
        Guid subscriptionId,
        MetricsSubscriptionKey key,
        Func<Task> sendInitial,
        CancellationToken cancellationToken)
    {
        MetricsSubscriptionRegistry.Registration registration;
        try
        {
            registration = registry.Register(connectionId, subscriptionId, key);
        }
        catch (MetricsSubscriptionLimitException)
        {
            throw Reject(MetricsRealtimeErrorCodes.SubscriptionLimitExceeded,
                "Достигнут лимит подписок на одном соединении.");
        }
        catch (InvalidOperationException exception)
        {
            throw Reject(MetricsRealtimeErrorCodes.InvalidSubscription, exception.Message);
        }

        try
        {
            if (registration.AddConnectionToGroup)
                await groups.AddToGroupAsync(connectionId, key.GroupName, cancellationToken).ConfigureAwait(false);

            await sendInitial().ConfigureAwait(false);
        }
        catch
        {
            await RollbackAsync(registry, groups, connectionId, subscriptionId, registration).ConfigureAwait(false);
            throw;
        }

        return new MetricsSubscriptionAck { SubscriptionId = subscriptionId, Interval = key.Interval };
    }

    public static async Task UnsubscribeAsync(
        MetricsSubscriptionRegistry registry,
        IGroupManager groups,
        string connectionId,
        Guid subscriptionId,
        CancellationToken cancellationToken)
    {
        MetricsSubscriptionRegistry.Removal removal = registry.Remove(connectionId, subscriptionId);
        if (removal.RemoveConnectionFromGroup)
            await groups.RemoveFromGroupAsync(connectionId, removal.Key.GroupName, cancellationToken).ConfigureAwait(false);
    }

    public static void RemoveConnection(MetricsSubscriptionRegistry registry, string connectionId) =>
        registry.RemoveConnection(connectionId);

    private static async Task RollbackAsync(
        MetricsSubscriptionRegistry registry,
        IGroupManager groups,
        string connectionId,
        Guid subscriptionId,
        MetricsSubscriptionRegistry.Registration registration)
    {
        if (registration.IsDuplicate)
            return;

        MetricsSubscriptionRegistry.Removal removal = registry.Remove(connectionId, subscriptionId);
        if (!removal.RemoveConnectionFromGroup)
            return;

        try
        {
            await groups.RemoveFromGroupAsync(connectionId, removal.Key.GroupName).ConfigureAwait(false);
        }
        catch
        {
            // Соединение может уже быть закрыто.
        }
    }

    private static HubException Reject(string code, string detail) => new($"{code}: {detail}");
}
