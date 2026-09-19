namespace NtStreamer.SDK.Models.Responses;

public class ServerMetricsResponse
{
    public int TotalChannels { get; set; }
    public int TotalSubscribers { get; set; }
    public double TotalBitrate { get; set; }
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
    public IReadOnlyList<ChannelMetricsResponse> Channels { get; set; } = Array.Empty<ChannelMetricsResponse>();
}
