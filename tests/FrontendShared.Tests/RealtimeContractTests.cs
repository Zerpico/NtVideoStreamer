using System.Text.Json;
using FluentAssertions;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Serialization;

namespace FrontendShared.Tests;

/// <summary>Контракты realtime должны переживать source-generated JSON.</summary>
public class RealtimeContractTests
{
    private static readonly JsonSerializerOptions Json = NtStreamerJsonOptions.Create();

    [Fact]
    public void MetricsHubRoutes_AreSeparatedByRole()
    {
        RealtimeRoutes.MetricSystem.Should().Be("/hubs/metrics/system");
        RealtimeRoutes.MetricChannels.Should().Be("/hubs/metrics/channels");
    }

    [Fact]
    public void SystemMetricsSubscription_RoundTripsWithoutChannelOptions()
    {
        var request = new SystemMetricsSubscriptionRequest
        {
            SubscriptionId = Guid.NewGuid(),
            Interval = TimeSpan.FromSeconds(3)
        };

        SystemMetricsSubscriptionRequest? round = JsonSerializer.Deserialize<SystemMetricsSubscriptionRequest>(
            JsonSerializer.Serialize(request, Json), Json);

        round.Should().NotBeNull();
        round!.SubscriptionId.Should().Be(request.SubscriptionId);
        round.Interval.Should().Be(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void ChannelChangedEvent_RoundTripsPolymorphicSource()
    {
        var change = new ChannelChangedEvent
        {
            Kind = ChannelChangeKind.Updated,
            Path = "cam",
            PreviousPath = "old",
            Channel = new ChannelInfoResponse
            {
                Path = "cam",
                Enabled = true,
                Status = new(ChannelPhase.Live),
                Source = new GeneratorSourceConfig { Path = "cam", Width = 640, Height = 480 },
                Tracks =
                [
                    new VideoTrackInfoResponse
                    {
                        Index = 0,
                        MediaType = MediaType.Video,
                        CodecType = CodecType.H264,
                        Width = 640,
                        Height = 480
                    }
                ]
            }
        };

        var json = JsonSerializer.Serialize(change, Json);
        var round = JsonSerializer.Deserialize<ChannelChangedEvent>(json, Json);

        round.Should().NotBeNull();
        round!.Kind.Should().Be(ChannelChangeKind.Updated);
        round.Path.Should().Be("cam");
        round.PreviousPath.Should().Be("old");
        round.Channel.Should().NotBeNull();
        round.Channel!.Source.Should().BeOfType<GeneratorSourceConfig>();
        round.Channel.Tracks.Should().ContainSingle().Which.CodecType.Should().Be(CodecType.H264);
    }

    [Fact]
    public void RemovedEvent_OmitsChannel()
    {
        var change = new ChannelChangedEvent
        {
            Kind = ChannelChangeKind.Removed,
            Path = "cam"
        };

        var round = JsonSerializer.Deserialize<ChannelChangedEvent>(
            JsonSerializer.Serialize(change, Json), Json);

        round.Should().NotBeNull();
        round!.Kind.Should().Be(ChannelChangeKind.Removed);
        round.Path.Should().Be("cam");
        round.Channel.Should().BeNull();
    }

    [Fact]
    public void ChannelDetailSubscription_RoundTripsIntervalAndOptions()
    {
        var request = new ChannelDetailSubscriptionRequest
        {
            SubscriptionId = Guid.NewGuid(),
            ChannelPath = "cam",
            Interval = TimeSpan.FromSeconds(2),
            IncludeSubscribers = true
        };

        string json = JsonSerializer.Serialize(request, Json);
        ChannelDetailSubscriptionRequest? round = JsonSerializer.Deserialize<ChannelDetailSubscriptionRequest>(json, Json);

        round.Should().NotBeNull();
        round!.SubscriptionId.Should().Be(request.SubscriptionId);
        round.ChannelPath.Should().Be("cam");
        round.Interval.Should().Be(TimeSpan.FromSeconds(2));
        round.IncludeSubscribers.Should().BeTrue();
    }

    [Fact]
    public void MetricsUpdate_RoundTripsSummary()
    {
        var update = new MetricsUpdate<ChannelsSummaryResponse>
        {
            SubscriptionId = Guid.NewGuid(),
            Interval = TimeSpan.FromSeconds(2),
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Data = new ChannelsSummaryResponse
            {
                TotalChannels = 1,
                TotalSubscribers = 2,
                TotalBitrate = 1234,
                Channels =
                [
                    new ChannelMetricsSummaryResponse
                    {
                        ChannelPath = "cam",
                        TotalBitrate = 1234,
                        SubscriberCount = 2
                    }
                ]
            }
        };

        MetricsUpdate<ChannelsSummaryResponse>? round = JsonSerializer.Deserialize<MetricsUpdate<ChannelsSummaryResponse>>(
            JsonSerializer.Serialize(update, Json), Json);

        round.Should().NotBeNull();
        round!.SubscriptionId.Should().Be(update.SubscriptionId);
        round.Interval.Should().Be(TimeSpan.FromSeconds(2));
        round.Data.TotalSubscribers.Should().Be(2);
        round.Data.Channels.Should().ContainSingle().Which.SubscriberCount.Should().Be(2);
    }

    [Fact]
    public void ChannelDetailUpdate_RoundTripsIncludeSubscribers()
    {
        var update = new ChannelDetailMetricsUpdate
        {
            SubscriptionId = Guid.NewGuid(),
            Interval = TimeSpan.FromSeconds(2),
            IncludeSubscribers = true,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Data = new ChannelMetricsResponse { ChannelPath = "cam" }
        };

        ChannelDetailMetricsUpdate? round = JsonSerializer.Deserialize<ChannelDetailMetricsUpdate>(
            JsonSerializer.Serialize(update, Json), Json);

        round.Should().NotBeNull();
        round!.SubscriptionId.Should().Be(update.SubscriptionId);
        round.IncludeSubscribers.Should().BeTrue();
        round.Data.ChannelPath.Should().Be("cam");
    }
}
