using OpenTelemetry;
using OpenTelemetry.Metrics;
using System.Diagnostics.Metrics;

namespace NtStreamer.Application.Services;

public class StreamingMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly ObservableGauge<double> _bitrate;
    private readonly ObservableGauge<int> _subscriberCount;
    private readonly MetricsCollector _collector;

    public StreamingMetrics(MetricsCollector collector)
    {
        _collector = collector;
        _meter = new Meter("NtStreamer", "1.0");

        _bitrate = _meter.CreateObservableGauge(
            "ntstreamer.bitrate",
            () => _collector.GetBitrates(),
            "bps",
            "Stream bitrate by channel and track");

        _subscriberCount = _meter.CreateObservableGauge(
            "ntstreamer.subscribers",
            () => _collector.GetSubscriberCounts(),
            description: "Number of subscribers by protocol");
    }

    public void Dispose()
    {
        _meter.Dispose();
    }
}
