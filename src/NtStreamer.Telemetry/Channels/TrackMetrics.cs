using NtStreamer.Core.Models;

namespace NtStreamer.Telemetry.Channels;

public class TrackMetrics
{
    public int TrackIndex { get; set; }
    public string Codec { get; set; } = string.Empty;
    public MediaType MediaType { get; set; }
    public double Bitrate { get; set; }
    public long TotalBytes { get; set; }
    public long TotalPackets { get; set; }
}
