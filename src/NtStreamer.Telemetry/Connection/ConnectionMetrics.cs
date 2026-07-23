using System.Threading;

namespace NtStreamer.Telemetry.Connection;

public class ConnectionMetrics
{
    private long _bytesSent;
    private long _bytesReceived;
    private long _mediaBytesSent;
    private long _mediaPacketsSent;

    public string ConnectionId { get; }
    public string Protocol { get; }
    public string RemoteEndPoint { get; }
    public DateTime ConnectedAt { get; }

    public long BytesSent => Interlocked.Read(ref _bytesSent);
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long MediaBytesSent => Interlocked.Read(ref _mediaBytesSent);
    public long MediaPacketsSent => Interlocked.Read(ref _mediaPacketsSent);

    public ConnectionMetrics(string connectionId, string protocol, string remoteEndPoint)
    {
        ConnectionId = connectionId;
        Protocol = protocol;
        RemoteEndPoint = remoteEndPoint;
        ConnectedAt = DateTime.UtcNow;
    }

    public void RecordSend(int bytes)
    {
        Interlocked.Add(ref _bytesSent, bytes);
    }

    public void RecordReceive(int bytes)
    {
        Interlocked.Add(ref _bytesReceived, bytes);
    }

    public void RecordMediaSend(int bytes)
    {
        Interlocked.Add(ref _mediaBytesSent, bytes);
        Interlocked.Increment(ref _mediaPacketsSent);
    }
}
