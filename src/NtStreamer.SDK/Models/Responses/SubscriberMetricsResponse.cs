namespace NtStreamer.SDK.Models.Responses;

public class SubscriberMetricsResponse
{
    public string SubscriberId { get; set; } = string.Empty;
    public StreamTransport Protocol { get; set; }
    public string RemoteEndPoint { get; set; } = string.Empty;
    public DateTime ConnectedAt { get; set; }
    public long BytesSent { get; set; }
    public long BytesReceived { get; set; }
    public long DroppedPackets { get; set; }
}
