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
}
