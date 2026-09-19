using NtStreamer.Core.Models;

namespace NtStreamer.Telemetry.Channels;

public class SubscriberMetrics
{
    public string SubscriberId { get; set; } = string.Empty;
    public StreamTransport Protocol { get; set; } = StreamTransport.Unknown;
    public string RemoteEndPoint { get; set; } = string.Empty;
    public DateTime ConnectedAt { get; set; }
    public long BytesSent { get; set; }
    public long BytesReceived { get; set; }
    public long DroppedPackets { get; set; }
}
