using NtStreamer.Telemetry.Connection;

namespace NtStreamer.Telemetry.Abstractions;

public interface IConnectionRegistry
{
    ConnectionMetrics CreateConnection(string protocol, string remoteEndPoint);
    void RemoveConnection(string connectionId);
    ConnectionMetrics? GetConnection(string connectionId);
    IEnumerable<ConnectionMetrics> GetAllConnections();
}
