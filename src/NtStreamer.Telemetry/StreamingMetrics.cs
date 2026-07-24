using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using System.Diagnostics.Metrics;

namespace NtStreamer.Telemetry;

public class StreamingMetrics : IStreamingMetrics, IHostedService
{
    private readonly Meter _meter;
    private readonly ObservableGauge<double> _bitrate;
    private readonly ObservableGauge<int> _subscriberCount;
    private readonly IMetricsCollector _collector;
    private readonly ILogger<StreamingMetrics> _logger;

    public StreamingMetrics(IMetricsCollector collector, ILogger<StreamingMetrics> logger)
    {
        _collector = collector;
        _logger = logger;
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

        _logger.LogInformation("StreamingMetrics initialized with Meter 'NtStreamer'");
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("StreamingMetrics hosted service started");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("StreamingMetrics hosted service stopping");
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _meter.Dispose();
    }
}
