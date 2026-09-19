using NtStreamer.Core.Models;

namespace NtStreamer.Telemetry.Channels;

public class ChannelMetrics
{
    public string ChannelPath { get; set; } = string.Empty;
    public double TotalBitrate { get; set; }
    public long SourceReconnects { get; set; }
    public IReadOnlyList<TrackMetrics> Tracks { get; set; } = Array.Empty<TrackMetrics>();
    public IReadOnlyList<SubscriberMetrics> Subscribers { get; set; } = Array.Empty<SubscriberMetrics>();
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
}

public class ServerMetrics
{
    public int TotalChannels { get; set; }
    public int TotalSubscribers { get; set; }
    public double TotalBitrate { get; set; }
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
    public IReadOnlyList<ChannelMetrics> Channels { get; set; } = Array.Empty<ChannelMetrics>();
}
