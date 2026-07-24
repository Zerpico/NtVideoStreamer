namespace NtStreamer.SDK.Models.Responses;

public class ChannelMetricsResponse
{
    public string ChannelPath { get; set; } = string.Empty;
    public double TotalBitrate { get; set; }
    public IReadOnlyList<TrackMetricsResponse> Tracks { get; set; } = Array.Empty<TrackMetricsResponse>();
    public IReadOnlyList<SubscriberMetricsResponse> Subscribers { get; set; } = Array.Empty<SubscriberMetricsResponse>();
    public Dictionary<string, int> SubscribersByProtocol { get; set; } = new();
}
