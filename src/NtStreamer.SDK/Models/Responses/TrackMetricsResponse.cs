namespace NtStreamer.SDK.Models.Responses;

public class TrackMetricsResponse
{
    public int TrackIndex { get; set; }
    public string Codec { get; set; } = string.Empty;
    public string MediaType { get; set; } = string.Empty;
    public double Bitrate { get; set; }
    public long TotalBytes { get; set; }
    public long TotalPackets { get; set; }
}
