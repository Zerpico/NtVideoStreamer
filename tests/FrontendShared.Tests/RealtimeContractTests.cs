using System.Text.Json;
using FluentAssertions;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;
using NtStreamer.SDK.Serialization;

namespace FrontendShared.Tests;

/// <summary>Контракты realtime должны переживать source-generated JSON.</summary>
public class RealtimeContractTests
{
    private static readonly JsonSerializerOptions Json = NtStreamerJsonOptions.Create();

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
                IsActive = true,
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
    public void MetricsSubscription_RoundTripsTimeSpanAndTopic()
    {
        var request = new MetricsSubscriptionRequest
        {
            SubscriptionId = Guid.NewGuid(),
            Topic = MetricsTopic.ChannelDetail,
            ChannelPath = "cam",
            Interval = TimeSpan.FromSeconds(2),
            IncludeSubscribers = true
        };

        string json = JsonSerializer.Serialize(request, Json);
        MetricsSubscriptionRequest? round = JsonSerializer.Deserialize<MetricsSubscriptionRequest>(json, Json);

        round.Should().NotBeNull();
        round!.SubscriptionId.Should().Be(request.SubscriptionId);
        round.Topic.Should().Be(MetricsTopic.ChannelDetail);
        round.ChannelPath.Should().Be("cam");
        round.Interval.Should().Be(TimeSpan.FromSeconds(2));
        round.IncludeSubscribers.Should().BeTrue();
    }

    [Fact]
    public void MetricsUpdate_RoundTripsSummary()
    {
        var update = new MetricsUpdate<ChannelsSummaryResponse>
        {
            Topic = MetricsTopic.ChannelsSummary,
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
        round!.Topic.Should().Be(MetricsTopic.ChannelsSummary);
        round.Data.TotalSubscribers.Should().Be(2);
        round.Data.Channels.Should().ContainSingle().Which.SubscriberCount.Should().Be(2);
    }
}
