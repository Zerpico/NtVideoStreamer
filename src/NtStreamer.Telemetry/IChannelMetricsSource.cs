namespace NtStreamer.Telemetry;

public interface IChannelMetricsSource
{
    IEnumerable<IChannelMetricsData> GetChannels();
    IChannelMetricsData? TryGetChannel(string path);
}
