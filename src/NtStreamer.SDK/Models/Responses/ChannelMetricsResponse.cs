namespace NtStreamer.SDK.Models.Responses;

public class ChannelMetricsResponse
{
    public string ChannelPath { get; set; } = string.Empty;

    /// <summary> Битрейт публикации (стадия channel) - что реально уходит зрителям, бит/с </summary>
    public double TotalBitrate { get; set; }

    /// <summary> Переподключения источника (реалтайм); 0 для файловых источников </summary>
    public long SourceReconnects { get; set; }

    public IReadOnlyList<TrackMetricsResponse> Tracks { get; set; } = Array.Empty<TrackMetricsResponse>();
    public IReadOnlyList<SubscriberMetricsResponse> Subscribers { get; set; } = Array.Empty<SubscriberMetricsResponse>();
    public Dictionary<StreamTransport, int> SubscribersByProtocol { get; set; } = new();
}
