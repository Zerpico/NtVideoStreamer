using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Иммутабельный снимок метрик одного соединения, публикуемый агрегатором раз в период.
/// Читается потребителями (REST/OTel) без блокировок.
/// </summary>
internal sealed class ConnectionMetricsSnapshot : IConnectionMetricsSnapshot
{
    public ConnectionMetricsSnapshot(
        string connectionId, StreamTransport protocol, string remoteEndPoint, DateTime connectedAt,
        long bytesSent, long bytesReceived)
    {
        ConnectionId = connectionId;
        Protocol = protocol;
        RemoteEndPoint = remoteEndPoint;
        ConnectedAt = connectedAt;
        BytesSent = bytesSent;
        BytesReceived = bytesReceived;
    }

    public string ConnectionId { get; }
    public StreamTransport Protocol { get; }
    public string RemoteEndPoint { get; }
    public DateTime ConnectedAt { get; }
    public long BytesSent { get; }
    public long BytesReceived { get; }
}
