using FluentAssertions;
using NtStreamer.Client.Shared.ViewModels;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

/// <summary>Режимы камеры вроде C310: MJPEG и YUY2, у YUY2 на больших кадрах частота ниже.</summary>
public class DeviceVideoModesTests
{
    private static readonly IReadOnlyList<VideoCapabilityResponse> C310 =
    [
        Raw(640, 480, 30, 15),
        Raw(1280, 720, 7.5, 5),
        Mjpeg(1280, 720, 30, 15),
        Mjpeg(640, 480, 30, 15),
        Raw(160, 120, 30),
    ];

    [Fact]
    public void Codecs_SplitIntoCameraAndTranscode()
    {
        DeviceVideoModes.CameraCodecs(C310).Should().Equal(CodecType.MJPEG);
        DeviceVideoModes.TranscodeCodecs(C310).Should().Equal(CodecType.H264, CodecType.HEVC, CodecType.VP8, CodecType.VP9);
    }

    [Fact]
    public void CameraCodec_NarrowsToItsOwnModes()
    {
        DeviceVideoModes.Sizes(C310, CodecType.MJPEG).Should().Equal((1280, 720), (640, 480));
        DeviceVideoModes.Fps(C310, CodecType.MJPEG, 1280, 720).Should().Equal(30, 15);
    }

    [Fact]
    public void TranscodeCodec_OffersAllSizes_AndFpsUnion()
    {
        DeviceVideoModes.Sizes(C310, CodecType.H264).Should().Equal((1280, 720), (640, 480), (160, 120));
        DeviceVideoModes.Fps(C310, CodecType.H264, 1280, 720).Should().Equal(30, 15, 7.5, 5);
    }

    [Fact]
    public void Capture_CameraCodec_TakesItsCompressedMode()
    {
        DeviceVideoMode? mode = DeviceVideoModes.Capture(C310, new(CodecType.MJPEG, 640, 480, 30));

        mode.Should().BeEquivalentTo(new DeviceVideoMode
        {
            Width = 640, Height = 480, Codec = CodecType.MJPEG, Fps = 30
        });
    }

    [Fact]
    public void Capture_Transcode_PrefersRaw_WhenItGivesTheFps()
    {
        DeviceVideoMode? mode = DeviceVideoModes.Capture(C310, new(CodecType.H264, 640, 480, 30));

        mode!.PixelFormat.Should().Be(PixelFormat.YUYV422);
        mode.Codec.Should().BeNull();
    }

    [Fact]
    public void Capture_Transcode_DecodesCompressed_WhenRawIsTooSlow()
    {
        DeviceVideoMode? mode = DeviceVideoModes.Capture(C310, new(CodecType.H264, 1280, 720, 30));

        mode!.Codec.Should().Be(CodecType.MJPEG);
        mode.PixelFormat.Should().BeNull();
        mode.Fps.Should().Be(30);
    }

    [Fact]
    public void Capture_ReturnsNull_ForUnknownMode()
    {
        DeviceVideoModes.Capture(C310, new(CodecType.MJPEG, 160, 120, 30)).Should().BeNull();
    }

    [Fact]
    public void Best_IsTheLargestCompressedMode()
    {
        DeviceVideoModes.Best(C310).Should().Be(new DeviceVideoChoice(CodecType.MJPEG, 1280, 720, 30));
    }

    [Fact]
    public void Best_FallsBackToRawWithTranscode()
    {
        DeviceVideoModes.Best([Raw(640, 480, 30), Raw(320, 240, 30)])
            .Should().Be(new DeviceVideoChoice(CodecType.H264, 640, 480, 30));
        DeviceVideoModes.Best([]).Should().BeNull();
    }

    [Fact]
    public void WithCodec_FromCameraToTranscode_MovesToBestRaw()
    {
        DeviceVideoChoice choice = new(CodecType.MJPEG, 1280, 720, 30);

        DeviceVideoModes.WithCodec(C310, choice, CodecType.H264)
            .Should().Be(new DeviceVideoChoice(CodecType.H264, 1280, 720, 7.5));
    }

    [Fact]
    public void WithCodec_BetweenTranscodeCodecs_KeepsSelection()
    {
        DeviceVideoChoice choice = new(CodecType.H264, 1280, 720, 30);

        DeviceVideoModes.WithCodec(C310, choice, CodecType.VP8)
            .Should().Be(choice with { Codec = CodecType.VP8 });
    }

    [Fact]
    public void WithCodec_ToCamera_DropsWhatItDoesNotGive()
    {
        DeviceVideoChoice choice = new(CodecType.H264, 160, 120, 30);

        DeviceVideoModes.WithCodec(C310, choice, CodecType.MJPEG)
            .Should().Be(new DeviceVideoChoice(CodecType.MJPEG, 1280, 720, 30));
    }

    [Fact]
    public void WithSize_KeepsFps_WhenAvailable()
    {
        DeviceVideoChoice choice = new(CodecType.MJPEG, 1280, 720, 15);

        DeviceVideoModes.WithSize(C310, choice, 640, 480).Fps.Should().Be(15);
        DeviceVideoModes.WithSize(C310, choice with { Codec = CodecType.H264, Fps = 7.5 }, 640, 480).Fps.Should().Be(30);
    }

    [Fact]
    public void FromConfig_ReadsTranscodeCodec_OverCaptureMode()
    {
        DeviceSourceConfig config = new()
        {
            Path = "cam",
            VideoDeviceId = "video-1",
            VideoMode = new DeviceVideoMode { Width = 1280, Height = 720, Codec = CodecType.MJPEG, Fps = 30 },
            Transcoding = new TranscodingConfig { Video = new VideoTranscodeConfig { Codec = CodecType.HEVC } }
        };

        DeviceVideoModes.FromConfig(C310, config).Should().Be(new DeviceVideoChoice(CodecType.HEVC, 1280, 720, 30));
    }

    [Fact]
    public void FromConfig_WithoutFps_TakesTheModeMaximum()
    {
        DeviceSourceConfig config = new()
        {
            Path = "cam",
            VideoDeviceId = "video-1",
            VideoMode = new DeviceVideoMode { Width = 1280, Height = 720, PixelFormat = PixelFormat.YUYV422 },
            Transcoding = new TranscodingConfig { Video = new VideoTranscodeConfig { Codec = CodecType.H264 } }
        };

        DeviceVideoModes.FromConfig(C310, config).Should().Be(new DeviceVideoChoice(CodecType.H264, 1280, 720, 7.5));
    }

    [Fact]
    public void FromConfig_WithoutMode_IsBest()
    {
        DeviceSourceConfig config = new() { Path = "cam", VideoDeviceId = "video-1" };

        DeviceVideoModes.FromConfig(C310, config).Should().Be(DeviceVideoModes.Best(C310));
    }

    [Fact]
    public void FromConfig_WithoutMode_KeepsTranscodeCodec()
    {
        DeviceSourceConfig config = new()
        {
            Path = "cam",
            VideoDeviceId = "video-1",
            Transcoding = new TranscodingConfig { Video = new VideoTranscodeConfig { Codec = CodecType.VP9 } }
        };

        DeviceVideoModes.FromConfig(C310, config).Should().Be(new DeviceVideoChoice(CodecType.VP9, 1280, 720, 7.5));
    }

    private static VideoCapabilityResponse Raw(int width, int height, params double[] fps) => new()
    {
        Width = width, Height = height, Kind = VideoFormatKind.Raw, PixelFormat = PixelFormat.YUYV422, Fps = fps
    };

    private static VideoCapabilityResponse Mjpeg(int width, int height, params double[] fps) => new()
    {
        Width = width, Height = height, Kind = VideoFormatKind.Compressed, Codec = CodecType.MJPEG, Fps = fps
    };
}
