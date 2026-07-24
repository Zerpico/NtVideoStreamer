using NtStreamer.Core.Abstractions;
using NtStreamer.Telemetry.Channels;

namespace NtStreamer.Telemetry;

public interface IChannelMetricsData
{
    string Path { get; }
    IReadOnlyList<TrackMetrics> GetAllTrackMetrics();
    IEnumerable<IMediaSubscriber> GetSubscribers();
}
