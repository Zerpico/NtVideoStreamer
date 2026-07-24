using NtStreamer.Telemetry;

namespace NtStreamer.Application.Services;

public class ChannelMetricsSource : IChannelMetricsSource
{
    private readonly ChannelRegistryService _channels;

    public ChannelMetricsSource(ChannelRegistryService channels)
    {
        _channels = channels;
    }

    public IEnumerable<IChannelMetricsData> GetChannels()
    {
        return _channels.Channels;
    }

    public IChannelMetricsData? TryGetChannel(string path)
    {
        return _channels.TryGetChannel(path);
    }
}
