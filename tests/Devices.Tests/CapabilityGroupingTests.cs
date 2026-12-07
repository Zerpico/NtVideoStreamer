using FluentAssertions;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Devices;

namespace Devices.Tests;

public class CapabilityGroupingTests
{
    private static readonly VideoFormat Mjpg = VideoFormat.Compressed(CodecType.MJPEG);
    private static readonly VideoFormat Yuy2 = VideoFormat.Raw(FramePixelFormat.YUYV422);
    private static readonly VideoFormat Nv12 = VideoFormat.Raw(FramePixelFormat.NV12);

    [Fact]
    public void GroupVideo_MergesFrameRatesPerSizeAndFormat()
    {
        var modes = new[]
        {
            new VideoMode(1280, 720, Yuy2, new FrameRate(10, 1)),
            new VideoMode(1920, 1080, Mjpg, new FrameRate(15, 1)),
            new VideoMode(1920, 1080, Mjpg, new FrameRate(30, 1)),
            new VideoMode(1920, 1080, Mjpg, new FrameRate(60, 2)),
            new VideoMode(1280, 720, Yuy2, new FrameRate(5, 1)),
        };

        var result = CapabilityGrouping.GroupVideo(modes);

        result.Should().HaveCount(2);
        result[0].Width.Should().Be(1920);
        result[0].Height.Should().Be(1080);
        result[0].Format.Should().Be(Mjpg);
        result[0].Format.Kind.Should().Be(VideoFormatKind.Compressed);
        result[0].FrameRates.Should().Equal(new FrameRate(30, 1), new FrameRate(15, 1));
        result[1].Format.Kind.Should().Be(VideoFormatKind.Raw);
        result[1].Format.Codec.Should().BeNull();
        result[1].Format.PixelFormat.Should().Be(FramePixelFormat.YUYV422);
        result[1].FrameRates.Should().Equal(new FrameRate(10, 1), new FrameRate(5, 1));
    }

    [Fact]
    public void GroupVideo_SameSize_CompressedBeforeRaw()
    {
        var modes = new[]
        {
            new VideoMode(640, 480, Yuy2, new FrameRate(30, 1)),
            new VideoMode(640, 480, Mjpg, new FrameRate(30, 1)),
        };

        CapabilityGrouping.GroupVideo(modes).Select(c => c.Format).Should().Equal(Mjpg, Yuy2);
    }

    [Fact]
    public void GroupVideo_KeepsFractionalRates()
    {
        var modes = new[] { new VideoMode(1920, 1080, Nv12, new FrameRate(30000, 1001)) };

        var rate = CapabilityGrouping.GroupVideo(modes)[0].FrameRates.Single();

        rate.Value.Should().BeApproximately(29.97, 0.01);
    }

    [Fact]
    public void GroupVideo_DropsInvalidModes()
    {
        var modes = new[]
        {
            new VideoMode(0, 0, Nv12, new FrameRate(30, 1)),
            new VideoMode(640, 480, Nv12, new FrameRate(0, 0)),
        };

        var result = CapabilityGrouping.GroupVideo(modes);

        result.Should().ContainSingle();
        result[0].FrameRates.Should().BeEmpty();
    }

    private static readonly VideoMode[] CameraModes =
    [
        new(640, 480, Yuy2, new FrameRate(30, 1)),
        new(1280, 720, Yuy2, new FrameRate(10, 1)),
        new(1280, 720, Mjpg, new FrameRate(15, 1)),
        new(1280, 720, Mjpg, new FrameRate(30, 1)),
        new(640, 480, Nv12, new FrameRate(30, 1)),
    ];

    [Fact]
    public void PickMode_NoConstraints_LargestCompressedFastest()
    {
        CapabilityGrouping.PickMode(CameraModes, new VideoModeRequest()).Should().Be(3);
    }

    [Fact]
    public void PickMode_ByFormat()
    {
        CapabilityGrouping.PickMode(CameraModes, new VideoModeRequest(Format: Yuy2)).Should().Be(1);
    }

    [Fact]
    public void PickMode_BySize()
    {
        CapabilityGrouping.PickMode(CameraModes, new VideoModeRequest(640, 480)).Should().Be(0);
        CapabilityGrouping.PickMode(CameraModes, new VideoModeRequest(640, 480, Nv12)).Should().Be(4);
    }

    [Theory]
    [InlineData(CodecType.H264)]
    [InlineData(CodecType.HEVC)]
    public void PickMode_SkipsUnsupportedSnapshotCodec_ButListsIt(CodecType codec)
    {
        var format = VideoFormat.Compressed(codec);
        VideoMode[] modes =
        [
            new(1280, 720, format, new FrameRate(30, 1)),
            new(1280, 720, Yuy2, new FrameRate(15, 1)),
        ];

        CapabilityGrouping.PickMode(modes, new VideoModeRequest(1280, 720)).Should().Be(1);
        CapabilityGrouping.PickMode(modes, new VideoModeRequest(Format: format)).Should().Be(-1);
        CapabilityGrouping.GroupVideo(modes).Select(c => c.Format).Should().Contain(format);
    }

    [Fact]
    public void PickMode_NoMatch_ReturnsMinusOne()
    {
        CapabilityGrouping.PickMode(CameraModes, new VideoModeRequest(1920, 1080)).Should().Be(-1);
        CapabilityGrouping.PickMode(CameraModes, new VideoModeRequest(Format: VideoFormat.Compressed(CodecType.H264))).Should().Be(-1);
        CapabilityGrouping.PickMode([], new VideoModeRequest()).Should().Be(-1);
    }

    [Fact]
    public void PickStreamMode_NoConstraints_LargestFastestThenCodec()
    {
        var h264 = VideoFormat.Compressed(CodecType.H264);
        var hevc = VideoFormat.Compressed(CodecType.HEVC);
        VideoMode[] modes =
        [
            new(1280, 720, Mjpg, new FrameRate(30, 1)),
            new(1280, 720, hevc, new FrameRate(30, 1)),
            new(1280, 720, h264, new FrameRate(30, 1)),
            new(1280, 720, Yuy2, new FrameRate(60, 1)),
            new(640, 480, h264, new FrameRate(60, 1)),
        ];

        CapabilityGrouping.PickStreamMode(modes, VideoModeRequest.Auto).Should().Be(3);
        CapabilityGrouping.PickStreamMode(modes, new VideoModeRequest(Fps: 30)).Should().Be(2);
    }

    [Fact]
    public void PickStreamMode_ByFps_MatchesFractionalRate()
    {
        VideoMode[] modes =
        [
            new(1920, 1080, Nv12, new FrameRate(30, 1)),
            new(1920, 1080, Nv12, new FrameRate(30000, 1001)),
        ];

        CapabilityGrouping.PickStreamMode(modes, new VideoModeRequest(Fps: 29.97)).Should().Be(1);
        CapabilityGrouping.PickStreamMode(modes, new VideoModeRequest(Fps: 25)).Should().Be(-1);
    }

    [Fact]
    public void GroupAudio_RemovesDuplicatesAndSorts()
    {
        var modes = new[]
        {
            new AudioCapability(SampleRate.Hz44100, 2, CodecType.PCM_S16LE),
            new AudioCapability(SampleRate.Hz48000, 1, CodecType.PCM_F32LE),
            new AudioCapability(SampleRate.Hz48000, 2, CodecType.PCM_F32LE),
            new AudioCapability(SampleRate.Hz48000, 2, CodecType.PCM_F32LE),
        };

        CapabilityGrouping.GroupAudio(modes).Should().Equal(
            new AudioCapability(SampleRate.Hz48000, 2, CodecType.PCM_F32LE),
            new AudioCapability(SampleRate.Hz48000, 1, CodecType.PCM_F32LE),
            new AudioCapability(SampleRate.Hz44100, 2, CodecType.PCM_S16LE));
    }
}
