using FluentAssertions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Core.Models.Telemetry;
using NtStreamer.Delivery.Common.Clients;

namespace Delivery.Tests;

public sealed class TtlClientSessionTrackerTests
{
    [Fact]
    public void Touch_ReusesSessionByAddressAndUserAgent_AndExpiresByTtl()
    {
        var events = new List<object>();
        var tracker = new TtlClientSessionTracker(
            new RecordingSink(events), TimeSpan.FromSeconds(60));

        var first = tracker.Touch("dash:cam", "10.0.0.5", "VLC/3", "10.0.0.5:5000");
        var second = tracker.Touch("dash:cam", "10.0.0.5", "VLC/3", "10.0.0.5:5001");
        first.Should().NotBeNull();
        second.Should().BeSameAs(first);
        tracker.Snapshot().Should().ContainSingle().Which.Should().BeSameAs(first);

        var other = tracker.Touch("dash:cam", "10.0.0.6", "mpv", "10.0.0.6:5002");
        other.Should().NotBeNull();
        tracker.Snapshot().Should().HaveCount(2);
        events.OfType<ConnectionOpenedMetric>().Should().HaveCount(2)
            .And.OnlyContain(evt => evt.Protocol == StreamTransport.Http);

        first!.ReportSent(1234);
        events.OfType<ConnectionSendMetric>().Should().ContainSingle(evt => evt.Bytes == 1234);

        tracker.Cleanup(first.LastSeenUtc.AddSeconds(61));
        tracker.Snapshot().Should().BeEmpty();
        events.OfType<ConnectionClosedMetric>().Should().HaveCount(2);
    }

    private sealed class RecordingSink(List<object> events) : IMetricsSink
    {
        public void Record<T>(T evt) where T : struct, IMetricEvent => events.Add(evt);
    }
}
