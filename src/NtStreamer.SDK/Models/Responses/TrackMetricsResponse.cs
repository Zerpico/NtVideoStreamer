using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

public class TrackMetricsResponse
{
    public int TrackIndex { get; set; }
    public CodecType Codec { get; set; }
    public MediaType MediaType { get; set; }
    public double Bitrate { get; set; }
    public long TotalBytes { get; set; }
    public long TotalPackets { get; set; }
}
