using FluentAssertions;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

public class PlaybackCandidateSelectorTests
{
    private static PlaybackOptionResponse Option(
        string id, StreamContainer container, params PlaybackTrackResponse[] tracks) =>
        new()
        {
            Id = id,
            Transport = StreamTransport.Ws,
            Container = container,
            Path = $"/mse/{container}/{id}",
            Tracks = tracks
        };

    private static PlaybackTrackResponse Video(int index, CodecType codec, string? hint) =>
        new() { Index = index, MediaType = MediaType.Video, CodecType = codec, CodecHint = hint };

    private static PlaybackTrackResponse Audio(int index, CodecType codec, string? hint) =>
        new() { Index = index, MediaType = MediaType.Audio, CodecType = codec, CodecHint = hint };

    private static ServerEndpointsResponse Endpoints() =>
        new()
        {
            ExternalBaseUrl = "http://localhost:8080",
            Protocols =
            [
                new ServerProtocolResponse { Name = StreamTransport.Ws, Scheme = "ws", Port = 8080 },
                new ServerProtocolResponse { Name = StreamTransport.Rtsp, Scheme = "rtsp", Port = 8554 }
            ]
        };

    private static PlaybackPlan Build(params PlaybackOptionResponse[] options) =>
        PlaybackCandidateSelector.Build(
            new PlaybackOptionsResponse { Options = options }, new Uri("http://localhost:8080/"), Endpoints());

    [Fact]
    public void BuildsFullVideoAudioAndFallbacks()
    {
        PlaybackPlan plan = Build(Option(
            "fmp4",
            StreamContainer.Fmp4,
            Video(0, CodecType.H264, "avc1.42E01E"),
            Audio(1, CodecType.AAC, "mp4a.40.2")));

        plan.Candidates.Should().HaveCount(3);
        plan.Candidates[0].SelectionKey.Should().Be("0,1");
        plan.Candidates[1].SelectionKey.Should().Be("0");
        plan.Candidates[2].SelectionKey.Should().Be("1");
        plan.Candidates[0].HasVideo.Should().BeTrue();
        plan.Candidates[0].HasAudio.Should().BeTrue();
        plan.Candidates[1].HasAudio.Should().BeFalse();
        plan.Candidates[2].HasVideo.Should().BeFalse();
    }

    [Fact]
    public void PrefersFmp4ForH264ForSameCoverage()
    {
        PlaybackPlan plan = Build(
            Option("webm", StreamContainer.Webm, Video(0, CodecType.H264, "avc1.42E01E"),
                Audio(1, CodecType.AAC, "mp4a.40.2")),
            Option("fmp4", StreamContainer.Fmp4, Video(0, CodecType.H264, "avc1.42E01E"),
                Audio(1, CodecType.AAC, "mp4a.40.2")));

        plan.Candidates[0].Container.Should().Be(StreamContainer.Fmp4);
    }

    [Fact]
    public void PrefersWebmForVp9ForSameCoverage()
    {
        PlaybackPlan plan = Build(
            Option("fmp4", StreamContainer.Fmp4, Video(0, CodecType.VP9, "vp09.00.10.08"),
                Audio(1, CodecType.OPUS, "opus")),
            Option("webm", StreamContainer.Webm, Video(0, CodecType.VP9, "vp9"),
                Audio(1, CodecType.OPUS, "opus")));

        plan.Candidates[0].Container.Should().Be(StreamContainer.Webm);
    }

    [Fact]
    public void PrefersFullCoverageOverVideoOnlyFromAnotherContainer()
    {
        PlaybackPlan plan = Build(
            Option("fmp4", StreamContainer.Fmp4, Video(0, CodecType.H264, "avc1.42E01E")),
            Option("webm", StreamContainer.Webm, Video(0, CodecType.VP9, "vp9"),
                Audio(1, CodecType.OPUS, "opus")));

        plan.Candidates[0].Container.Should().Be(StreamContainer.Webm);
        plan.Candidates[0].HasAudio.Should().BeTrue();
    }

    [Fact]
    public void AppendsTrackSelectionToUrl()
    {
        PlaybackPlan plan = Build(Option(
            "fmp4",
            StreamContainer.Fmp4,
            Video(0, CodecType.H264, "avc1.42E01E"),
            Audio(1, CodecType.AAC, "mp4a.40.2")));

        plan.Candidates[0].Url.Should().Be("ws://localhost:8080/mse/Fmp4/fmp4?tracks=0%2C1");
        plan.Candidates[1].Url.Should().EndWith("?tracks=0");
        plan.Candidates[2].Url.Should().EndWith("?tracks=1");
    }

    [Fact]
    public void BuildsMimeFromCodecHints()
    {
        PlaybackPlan plan = Build(Option(
            "fmp4",
            StreamContainer.Fmp4,
            Video(0, CodecType.H264, "avc1.42E01E"),
            Audio(1, CodecType.AAC, "mp4a.40.2")));

        plan.Candidates[0].Mime.Should().Be("video/mp4; codecs=\"avc1.42E01E,mp4a.40.2\"");
    }

    [Fact]
    public void MissingCodecHintLeavesMimeUnknown()
    {
        PlaybackPlan plan = Build(Option(
            "fmp4",
            StreamContainer.Fmp4,
            Video(0, CodecType.H264, null),
            Audio(1, CodecType.AAC, "mp4a.40.2")));

        plan.Candidates[0].Mime.Should().BeNull();
    }

    [Fact]
    public void KeepsRtspCandidateWithoutTrackSelection()
    {
        PlaybackOptionResponse rtsp = new()
        {
            Id = "rtsp",
            Transport = StreamTransport.Rtsp,
            Container = null,
            Path = "/channel",
            Tracks = [Video(0, CodecType.H264, null), Audio(1, CodecType.AAC, null)]
        };

        PlaybackPlan plan = Build(rtsp);

        plan.Candidates.Should().ContainSingle();
        plan.Candidates[0].Transport.Should().Be(StreamTransport.Rtsp);
        plan.Candidates[0].Url.Should().Be("rtsp://localhost:8554/channel");
        plan.Candidates[0].Mime.Should().BeNull();
    }

    [Fact]
    public void WebSocketCandidateDoesNotDependOnExternalLinkEndpoint()
    {
        PlaybackPlan plan = PlaybackCandidateSelector.Build(
            new PlaybackOptionsResponse
            {
                Options = [Option("fmp4", StreamContainer.Fmp4, Video(0, CodecType.H264, "avc1.42E01E"))]
            },
            new Uri("http://localhost:8080/"));

        plan.Candidates.Should().ContainSingle();
        plan.Candidates[0].Url.Should().Be("ws://localhost:8080/mse/Fmp4/fmp4?tracks=0");
    }
}
