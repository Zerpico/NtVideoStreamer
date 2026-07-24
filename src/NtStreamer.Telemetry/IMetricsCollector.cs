using NtStreamer.Telemetry.Channels;
using OpenTelemetry;
using System.Diagnostics.Metrics;

namespace NtStreamer.Telemetry;

public interface IMetricsCollector
{
    ChannelMetrics? GetChannelMetrics(string channelPath);
    ServerMetrics GetServerMetrics();
    IEnumerable<Measurement<double>> GetBitrates();
    IEnumerable<Measurement<int>> GetSubscriberCounts();
}
