using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Delivery.Common.Clients;

/// <summary>
/// Tracks logical HTTP delivery clients by remote address + User-Agent. Repeated
/// manifest/segment requests within the TTL reuse one session; idle sessions expire.
/// </summary>
public sealed class TtlClientSessionTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<string, TtlClientSession> _clients = new(StringComparer.Ordinal);
    private readonly IMetricsSink? _metricsSink;
    private readonly TimeSpan _idleTimeout;
    private bool _closed;

    public TtlClientSessionTracker(IMetricsSink? metricsSink, TimeSpan idleTimeout)
    {
        if (idleTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(idleTimeout));
        _metricsSink = metricsSink;
        _idleTimeout = idleTimeout;
    }

    public TtlClientSession? Touch(
        string subscriberPrefix,
        string? remoteAddress,
        string? userAgent,
        string? remoteEndPoint = null)
    {
        var address = string.IsNullOrWhiteSpace(remoteAddress) ? "unknown" : remoteAddress.Trim();
        var agent = string.IsNullOrWhiteSpace(userAgent) ? string.Empty : userAgent.Trim();
        if (agent.Length > 256)
            agent = agent[..256];
        var key = address + "\n" + agent;
        var now = DateTimeOffset.UtcNow;

        lock (_gate)
        {
            if (_closed)
                return null;
            if (_clients.TryGetValue(key, out var existing))
            {
                existing.Touch(now);
                return existing;
            }

            var connectionId = Guid.NewGuid().ToString();
            var connection = new ConnectionMetricsReporter(_metricsSink, connectionId);
            var session = new TtlClientSession($"{subscriberPrefix}:{connectionId}", connection, now);
            _clients[key] = session;
            connection.Opened(StreamTransport.Http, remoteEndPoint ?? address);
            return session;
        }
    }

    public ISubscriberIdentity[] Snapshot()
    {
        lock (_gate)
            return _clients.Values.ToArray();
    }

    public void Cleanup(DateTimeOffset now)
    {
        List<TtlClientSession>? expired = null;
        lock (_gate)
        {
            foreach (var pair in _clients.ToArray())
            {
                if (now - pair.Value.LastSeenUtc < _idleTimeout)
                    continue;
                _clients.Remove(pair.Key);
                (expired ??= new()).Add(pair.Value);
            }
        }

        if (expired is not null)
            foreach (var client in expired)
                client.Close();
    }

    public void CloseAll()
    {
        TtlClientSession[] clients;
        lock (_gate)
        {
            _closed = true;
            clients = _clients.Values.ToArray();
            _clients.Clear();
        }

        foreach (var client in clients)
            client.Close();
    }
}
