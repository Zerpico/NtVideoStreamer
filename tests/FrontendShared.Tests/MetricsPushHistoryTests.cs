using FluentAssertions;
using NtStreamer.Client.Core.Models.Metrics;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

public sealed class MetricsPushHistoryTests
{
    [Fact]
    public void AppendSummary_UsesServerCaptureTimeForAggregateHistory()
    {
        var history = new MetricsHistory();
        DateTimeOffset capturedAt = new(2026, 11, 15, 12, 34, 56, TimeSpan.Zero);

        history.AppendSummary(new ChannelsSummaryResponse
        {
            TotalBitrate = 2_000_000,
            TotalSubscribers = 3,
            Channels = [new ChannelMetricsSummaryResponse { ChannelPath = "cam" }]
        }, capturedAt);

        ChartPoint point = history.ServerBitrate().Should().ContainSingle().Subject;
        point.Ts.Should().Be(capturedAt.ToUnixTimeMilliseconds());
        point.Value.Should().Be(2);
        history.ServerSubscribers().Should().ContainSingle().Which.Value.Should().Be(3);
    }

    [Fact]
    public void AppendChannelDetail_UsesServerCaptureTimeForStageHistory()
    {
        var history = new MetricsHistory();
        DateTimeOffset capturedAt = new(2026, 11, 15, 12, 35, 0, TimeSpan.Zero);
        var detail = new ChannelMetricsResponse
        {
            ChannelPath = "cam",
            Tracks =
            [
                new VideoTrackMetricsResponse
                {
                    TrackIndex = 0,
                    MediaType = MediaType.Video,
                    Stages = [new StageMetricsResponse { Stage = MetricsStage.Source, Bitrate = 1_000_000, AvgDuration = TimeSpan.FromMilliseconds(12) }]
                }
            ]
        };

        history.AppendChannelDetail(detail, capturedAt);

        ChartPoint latency = history.TrackStageLatency("cam", 0).Should().ContainSingle().Subject;
        latency.Ts.Should().Be(capturedAt.ToUnixTimeMilliseconds());
        latency.Value.Should().Be(12);
        history.TrackStageBitrate("cam", 0).Should().ContainSingle().Which.Value.Should().Be(1);
    }

    [Fact]
    public void DiagnosticsRow_UsesSummaryUntilDetailsArrive_AndFallsBackAfterClear()
    {
        var row = new DiagnosticsChannelRow();
        row.UpdateSummary(new ChannelMetricsSummaryResponse
        {
            ChannelPath = "cam",
            TotalBitrate = 1_000_000,
            SubscriberCount = 2,
            SubscribersByProtocol = new Dictionary<StreamTransport, int> { [StreamTransport.Rtsp] = 2 }
        });

        row.Path.Should().Be("cam");
        row.SubscriberCount.Should().Be(2);
        row.Metrics.Subscribers.Should().BeEmpty();

        row.UpdateDetail(new ChannelMetricsResponse
        {
            ChannelPath = "cam",
            Subscribers = [new SubscriberMetricsResponse { SubscriberId = "sub-1" }]
        });
        row.Metrics.Subscribers.Should().ContainSingle();

        row.ClearDetail();
        row.SubscriberCount.Should().Be(2);
        row.Metrics.Subscribers.Should().BeEmpty();
    }
}
