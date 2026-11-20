using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Realtime;

internal readonly record struct MetricsSubscriptionKey(
    string? ChannelPath,
    TimeSpan Interval,
    bool IncludeSubscribers)
{
    public string GroupName
    {
        get
        {
            string value = $"{ChannelPath ?? string.Empty}\n{Interval.Ticks}\n{IncludeSubscribers}";
            return $"metrics:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))}";
        }
    }
}

public abstract class MetricsSubscriptionRegistry
{
    private sealed class GroupState(TimeSpan interval, DateTimeOffset firstSendAt)
    {
        public TimeSpan Interval { get; } = interval;
        public DateTimeOffset NextSendAt { get; set; } = firstSendAt;
        public Dictionary<string, int> ConnectionReferences { get; } = new(StringComparer.Ordinal);
    }

    internal readonly record struct Registration(
        MetricsSubscriptionKey Key,
        bool IsDuplicate,
        bool AddConnectionToGroup);

    internal readonly record struct Removal(
        bool Found,
        MetricsSubscriptionKey Key,
        bool RemoveConnectionFromGroup);

    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<Guid, MetricsSubscriptionKey>> _byConnection =
        new(StringComparer.Ordinal);
    private readonly Dictionary<MetricsSubscriptionKey, GroupState> _groups = new();
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly int _maxSubscriptionsPerConnection;

    protected MetricsSubscriptionRegistry(IOptions<RealtimeConfig> config)
    {
        RealtimeConfig value = config.Value;
        MetricsSubscriptionPolicy.ResolveInterval(null, value.MetricsDefaultInterval);

        if (value.MaxMetricsSubscriptionsPerConnection <= 0)
            throw new InvalidOperationException("Realtime.MaxMetricsSubscriptionsPerConnection must be greater than zero.");

        _maxSubscriptionsPerConnection = value.MaxMetricsSubscriptionsPerConnection;
    }

    internal Registration Register(string connectionId, Guid subscriptionId, MetricsSubscriptionKey key)
    {
        lock (_gate)
        {
            if (!_byConnection.TryGetValue(connectionId, out Dictionary<Guid, MetricsSubscriptionKey>? subscriptions))
            {
                subscriptions = new Dictionary<Guid, MetricsSubscriptionKey>();
                _byConnection.Add(connectionId, subscriptions);
            }

            if (subscriptions.TryGetValue(subscriptionId, out MetricsSubscriptionKey existing))
            {
                if (existing != key)
                    throw new InvalidOperationException("SubscriptionId is already used for a different subscription.");

                return new Registration(key, IsDuplicate: true, AddConnectionToGroup: false);
            }

            if (subscriptions.Count >= _maxSubscriptionsPerConnection)
                throw new MetricsSubscriptionLimitException();

            subscriptions.Add(subscriptionId, key);

            if (!_groups.TryGetValue(key, out GroupState? group))
            {
                group = new GroupState(key.Interval, DateTimeOffset.UtcNow + key.Interval);
                _groups.Add(key, group);
            }

            bool addConnection = !group.ConnectionReferences.TryGetValue(connectionId, out int references);
            group.ConnectionReferences[connectionId] = references + 1;
            Pulse();
            return new Registration(key, IsDuplicate: false, AddConnectionToGroup: addConnection);
        }
    }

    internal Removal Remove(string connectionId, Guid subscriptionId)
    {
        lock (_gate)
        {
            if (!_byConnection.TryGetValue(connectionId, out Dictionary<Guid, MetricsSubscriptionKey>? subscriptions)
                || !subscriptions.Remove(subscriptionId, out MetricsSubscriptionKey key))
            {
                return new Removal(false, default, false);
            }

            if (subscriptions.Count == 0)
                _byConnection.Remove(connectionId);

            if (!_groups.TryGetValue(key, out GroupState? group)
                || !group.ConnectionReferences.TryGetValue(connectionId, out int references))
            {
                Pulse();
                return new Removal(true, key, false);
            }

            bool removeConnection = references == 1;
            if (removeConnection)
                group.ConnectionReferences.Remove(connectionId);
            else
                group.ConnectionReferences[connectionId] = references - 1;

            if (group.ConnectionReferences.Count == 0)
                _groups.Remove(key);

            Pulse();
            return new Removal(true, key, removeConnection);
        }
    }

    internal void RemoveConnection(string connectionId)
    {
        lock (_gate)
        {
            if (!_byConnection.Remove(connectionId, out Dictionary<Guid, MetricsSubscriptionKey>? subscriptions))
                return;

            foreach (MetricsSubscriptionKey key in subscriptions.Values.Distinct())
            {
                if (!_groups.TryGetValue(key, out GroupState? group))
                    continue;

                group.ConnectionReferences.Remove(connectionId);
                if (group.ConnectionReferences.Count == 0)
                    _groups.Remove(key);
            }

            Pulse();
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _byConnection.Clear();
            _groups.Clear();
            Pulse();
        }
    }

    internal IReadOnlyList<string> RemoveGroup(MetricsSubscriptionKey key)
    {
        lock (_gate)
        {
            if (!_groups.Remove(key, out GroupState? group))
                return Array.Empty<string>();

            foreach (string connectionId in group.ConnectionReferences.Keys)
            {
                if (!_byConnection.TryGetValue(connectionId, out Dictionary<Guid, MetricsSubscriptionKey>? subscriptions))
                    continue;

                foreach (Guid id in subscriptions.Where(pair => pair.Value == key).Select(pair => pair.Key).ToArray())
                    subscriptions.Remove(id);

                if (subscriptions.Count == 0)
                    _byConnection.Remove(connectionId);
            }

            string[] connections = group.ConnectionReferences.Keys.ToArray();
            Pulse();
            return connections;
        }
    }

    internal IReadOnlyList<MetricsSubscriptionKey> TakeDue(DateTimeOffset now)
    {
        lock (_gate)
        {
            var due = new List<MetricsSubscriptionKey>();
            foreach ((MetricsSubscriptionKey key, GroupState group) in _groups)
            {
                if (group.NextSendAt > now)
                    continue;

                due.Add(key);
                // Skip missed ticks rather than sending a burst after a slow mapping or network write.
                group.NextSendAt = now + group.Interval;
            }

            return due;
        }
    }

    internal TimeSpan? GetDelayUntilNextSend(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_groups.Count == 0)
                return null;

            DateTimeOffset next = _groups.Values.Min(group => group.NextSendAt);
            return next <= now ? TimeSpan.Zero : next - now;
        }
    }

    internal async Task WaitForChangeAsync(TimeSpan? timeout, CancellationToken cancellationToken)
    {
        if (timeout is { } delay)
            await _changed.WaitAsync(delay, cancellationToken).ConfigureAwait(false);
        else
            await _changed.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private void Pulse()
    {
        try
        {
            _changed.Release();
        }
        catch (SemaphoreFullException)
        {
            // Changes are coalesced; the publisher re-reads the registry after waking.
        }
    }
}

public sealed class SystemMetricsSubscriptionRegistry : MetricsSubscriptionRegistry
{
    public SystemMetricsSubscriptionRegistry(IOptions<RealtimeConfig> config) : base(config)
    {
    }
}

public sealed class ChannelMetricsSubscriptionRegistry : MetricsSubscriptionRegistry
{
    public ChannelMetricsSubscriptionRegistry(IOptions<RealtimeConfig> config) : base(config)
    {
    }
}

internal sealed class MetricsSubscriptionLimitException : Exception
{
}
