using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Delivery.Dash;

namespace Dash.Tests;

public sealed class DashManifestBuilderTests
{
    private static readonly XNamespace Dash = "urn:mpeg:dash:schema:mpd:2011";

    [Fact]
    public void Build_WritesDynamicMpdWithVideoAndAudioRepresentations()
    {
        var config = new MuxerConfig
        {
            SegmentDurationMs = 2000,
            WindowSegments = 8
        };
        var reps = new[]
        {
            new DashManifestRepresentation(
                "video", MediaType.Video, CodecType.H264, "avc1.64001f",
                1280, 720, 25, 0, 0, 4_000_000, 90_000,
                [
                    new DashSegmentInfo(25, 48_000, 180_000),
                    new DashSegmentInfo(26, 228_000, 180_000)
                ]),
            new DashManifestRepresentation(
                "audio", MediaType.Audio, CodecType.AAC, "mp4a.40.2",
                0, 0, 0, 48_000, 2, 128_000, 48_000,
                [
                    new DashSegmentInfo(41, 24_000, 96_000)
                ])
        };
        var availability = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var publish = availability.AddSeconds(12);

        var bytes = DashManifestBuilder.Build(
            "pres-1", availability, publish, config, reps);
        var doc = XDocument.Parse(Encoding.UTF8.GetString(bytes));
        var mpd = doc.Root!;

        mpd.Name.Should().Be(Dash + "MPD");
        mpd.Attribute("type")!.Value.Should().Be("dynamic");
        mpd.Attribute("profiles")!.Value.Should().Contain("isoff-live");
        mpd.Attribute("availabilityStartTime")!.Value.Should().Be("2026-12-16T10:00:00.000Z");
        mpd.Attribute("publishTime")!.Value.Should().Be("2026-12-16T10:00:12.000Z");
        mpd.Attribute("minimumUpdatePeriod")!.Value.Should().Be("PT1S");
        mpd.Attribute("minBufferTime")!.Value.Should().Be("PT2S");
        mpd.Attribute("timeShiftBufferDepth")!.Value.Should().Be("PT16S");
        mpd.Attribute("suggestedPresentationDelay")!.Value.Should().Be("PT2S");

        var period = mpd.Element(Dash + "Period")!;
        period.Attribute("start")!.Value.Should().Be("PT0S");
        var sets = period.Elements(Dash + "AdaptationSet").ToList();
        sets.Should().HaveCount(2);

        var video = sets.Single(s => s.Attribute("contentType")!.Value == "video");
        var videoRep = video.Element(Dash + "Representation")!;
        videoRep.Attribute("id")!.Value.Should().Be("video");
        videoRep.Attribute("mimeType")!.Value.Should().Be("video/mp4");
        videoRep.Attribute("codecs")!.Value.Should().Be("avc1.64001f");
        videoRep.Attribute("width")!.Value.Should().Be("1280");
        videoRep.Attribute("height")!.Value.Should().Be("720");
        videoRep.Attribute("bandwidth")!.Value.Should().Be("4000000");
        var videoTemplate = videoRep.Element(Dash + "SegmentTemplate")!;
        videoTemplate.Attribute("timescale")!.Value.Should().Be("90000");
        videoTemplate.Attribute("initialization")!.Value.Should().Be("init/video/pres-1");
        videoTemplate.Attribute("media")!.Value.Should().Be("segments/video/pres-1/$Number$.m4s");
        videoTemplate.Attribute("startNumber")!.Value.Should().Be("25");
        var videoTimeline = videoTemplate.Element(Dash + "SegmentTimeline")!
            .Elements(Dash + "S").ToList();
        videoTimeline.Should().HaveCount(2);
        videoTimeline[0].Attribute("t")!.Value.Should().Be("48000");
        videoTimeline[0].Attribute("d")!.Value.Should().Be("180000");
        videoTimeline[1].Attribute("t")!.Value.Should().Be("228000");

        var audio = sets.Single(s => s.Attribute("contentType")!.Value == "audio");
        var audioRep = audio.Element(Dash + "Representation")!;
        audioRep.Attribute("id")!.Value.Should().Be("audio");
        audioRep.Attribute("mimeType")!.Value.Should().Be("audio/mp4");
        audioRep.Attribute("audioSamplingRate")!.Value.Should().Be("48000");
        audioRep.Attribute("bandwidth")!.Value.Should().Be("128000");
        audioRep.Element(Dash + "AudioChannelConfiguration")!
            .Attribute("value")!.Value.Should().Be("2");
        var audioTemplate = audioRep.Element(Dash + "SegmentTemplate")!;
        audioTemplate.Attribute("startNumber")!.Value.Should().Be("41");
        audioTemplate.Attribute("initialization")!.Value.Should().Be("init/audio/pres-1");
        audioTemplate.Attribute("media")!.Value.Should().Be("segments/audio/pres-1/$Number$.m4s");
    }
}
