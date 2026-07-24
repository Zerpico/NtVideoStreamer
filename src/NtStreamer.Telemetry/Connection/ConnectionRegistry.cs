using System.Collections.Concurrent;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Telemetry.Connection;

public class ConnectionRegistry : IConnectionRegistry
{
    private readonly ConcurrentDictionary<string, ConnectionMetrics> _connections = new();

    public ConnectionMetrics CreateConnection(string protocol, string remoteEndPoint)
    {
        var connectionId = Guid.NewGuid().ToString();
        var metrics = new ConnectionMetrics(connectionId, protocol, remoteEndPoint);
        _connections.TryAdd(connectionId, metrics);
        return metrics;
    }

    public void RemoveConnection(string connectionId)
    {
        _connections.TryRemove(connectionId, out _);
    }

    public ConnectionMetrics? GetConnection(string connectionId)
    {
        _connections.TryGetValue(connectionId, out var metrics);
        return metrics;
    }

    public IEnumerable<ConnectionMetrics> GetAllConnections()
    {
        return _connections.Values;
    }
}
