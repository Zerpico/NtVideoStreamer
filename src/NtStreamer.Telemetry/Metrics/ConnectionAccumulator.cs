using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Core.Models.Telemetry;
using NtStreamer.Telemetry.Abstractions;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Накопитель метрик одного соединения подписчика (по <c>ConnectionId</c>): метаданные из
/// <see cref="ConnectionOpenedMetric"/> + счётчики отправленных/принятых байтов. Живёт только
/// внутри цикла агрегатора (single reader), поэтому без блокировок. <see cref="LastSeenUtc"/>
/// используется для TTL-очистки, если событие Closed потерялось.
/// </summary>
internal sealed class ConnectionAccumulator
{
    private readonly string _connectionId;

    private long _bytesSent;
    private long _bytesReceived;

    public ConnectionAccumulator(string connectionId, StreamTransport protocol, string remoteEndPoint)
    {
        _connectionId = connectionId;
        Protocol = protocol;
        RemoteEndPoint = remoteEndPoint;
        ConnectedAt = DateTime.UtcNow;
    }

    public StreamTransport Protocol { get; }
    public string RemoteEndPoint { get; }
    public DateTime ConnectedAt { get; }

    public DateTime LastSeenUtc { get; private set; } = DateTime.UtcNow;
    public void Touch() => LastSeenUtc = DateTime.UtcNow;

    /// <summary>Учесть отправку клиенту.</summary>
    public void RecordSend(int bytes) => _bytesSent += bytes;

    public void RecordReceive(int bytes) => _bytesReceived += bytes;

    /// <summary>Снять иммутабельный снимок соединения.</summary>
    public IConnectionMetricsSnapshot Snapshot() => new ConnectionMetricsSnapshot(
        _connectionId, Protocol, RemoteEndPoint, ConnectedAt, _bytesSent, _bytesReceived);
}
