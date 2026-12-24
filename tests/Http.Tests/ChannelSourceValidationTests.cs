using FluentAssertions;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Validation.Channels;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Problems;

namespace Http.Tests;

public class ChannelSourceValidatorsTests
{
    private readonly ChannelSourceV1Validator _v1 = new();
    private readonly ChannelSourceV2Validator _v2 = new();

    private ApiValidationResult Validate(SourceConfig request, int apiVersion) =>
        (apiVersion >= 2 ? _v2.Validate(request) : _v1.Validate(request))!;

    [Fact]
    public void Generator_ReportsFieldCodesAndParameters()
    {
        var request = new GeneratorSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            Width = 17,
            Height = 480,
            Fps = 0,
            Pattern = (FrameGeneratorType)999,
        };

        var validation = Validate(request, apiVersion: 1);

        validation.HasErrors.Should().BeTrue();
        validation.Violations.Should().Contain(v =>
            v.Field == "width" && v.Code == ApiProblemCodes.InvalidValue);
        validation.Violations.Should().Contain(v =>
            v.Field == "fps"
            && v.Code == ApiProblemCodes.OutOfRange
            && (int?)v.Params!["min"] == 1
            && (int?)v.Params!["max"] == 120);
        validation.Violations.Should().Contain(v =>
            v.Field == "pattern" && v.Code == ApiProblemCodes.UnsupportedValue);
    }

    [Fact]
    public void Generator_V2OnlyRules_AreIgnoredForV1()
    {
        var request = new GeneratorSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            Width = 640,
            Height = 480,
            Fps = 25,
            Pattern = FrameGeneratorType.Box,
            Bitrate = 1_000_000_000,
            Quality = 150,
        };

        Validate(request, apiVersion: 1).HasErrors.Should().BeFalse();

        var v2 = Validate(request, apiVersion: 2);
        v2.Violations.Should().Contain(v => v.Field == "bitrate" && v.Code == ApiProblemCodes.OutOfRange);
        v2.Violations.Should().Contain(v => v.Field == "quality" && v.Code == ApiProblemCodes.OutOfRange);
    }

    [Fact]
    public void Generator_QualityAndBitrateConflict_IsReportedOnQuality()
    {
        var request = new GeneratorSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            Width = 640,
            Height = 480,
            Fps = 25,
            Pattern = FrameGeneratorType.Box,
            Quality = 50,
            Bitrate = 4000,
        };

        var validation = Validate(request, apiVersion: 2);

        validation.Violations.Should().ContainSingle(v =>
            v.Field == "quality" && v.Code == ApiProblemCodes.InvalidValue);
    }

    [Fact]
    public void File_RequiresStorageFileId()
    {
        var request = new FileSourceConfig { Path = "clip", Enabled = true, StorageFileId = null };

        var validation = Validate(request, apiVersion: 1);

        validation.Violations.Should().ContainSingle(v =>
            v.Field == "storageFileId" && v.Code == ApiProblemCodes.Required);
    }

    [Fact]
    public void Device_InvalidTranscoding_UsesNestedFieldPath()
    {
        var request = new DeviceSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            VideoDeviceId = "cam-1",
            Transcoding = new TranscodingConfig
            {
                Video = new VideoTranscodeConfig { Codec = (CodecType)9999 },
            },
        };

        var validation = Validate(request, apiVersion: 1);

        validation.Violations.Should().Contain(v =>
            v.Field == "transcoding.video.codec" && v.Code == ApiProblemCodes.UnsupportedValue);
    }

    [Fact]
    public void Device_InvalidVideoMode_IsReportedOnVideoModeFields()
    {
        var request = new DeviceSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            VideoDeviceId = "cam-1",
            VideoMode = new DeviceVideoMode
            {
                Width = 1280,
                Height = 720,
                PixelFormat = PixelFormat.Unknown,
                Codec = (CodecType)9999,
            },
        };

        var validation = Validate(request, apiVersion: 1);

        validation.Violations.Should().Contain(v =>
            v.Field == "videoMode.pixelFormat" && v.Code == ApiProblemCodes.UnsupportedValue);
        validation.Violations.Should().Contain(v =>
            v.Field == "videoMode.codec" && v.Code == ApiProblemCodes.UnsupportedValue);
    }

    [Fact]
    public void Device_InvalidAudioMode_IsReportedOnAudioModeFields()
    {
        var request = new DeviceSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            VideoDeviceId = "cam-1",
            AudioMode = new AudioCapabilityResponse
            {
                Codec = (CodecType)9999,
                Channels = 0,
            },
        };

        var validation = Validate(request, apiVersion: 1);

        validation.Violations.Should().Contain(v =>
            v.Field == "audioMode.codec" && v.Code == ApiProblemCodes.UnsupportedValue);
        validation.Violations.Should().Contain(v =>
            v.Field == "audioMode.channels" && v.Code == ApiProblemCodes.OutOfRange);
        validation.Violations.Should().Contain(v =>
            v.Field == "audioMode.sampleRate" && v.Code == ApiProblemCodes.OutOfRange);
    }

    [Fact]
    public void Device_ValidModes_PassValidation()
    {
        var request = new DeviceSourceConfig
        {
            Path = "camera-1",
            Enabled = true,
            VideoDeviceId = "cam-1",
            VideoMode = new DeviceVideoMode
            {
                Width = 1280,
                Height = 720,
                PixelFormat = PixelFormat.NV12,
            },
            AudioMode = new AudioCapabilityResponse
            {
                Codec = CodecType.PCM_S16LE,
                SampleRate = SampleRate.Hz48000,
                Channels = 2,
            },
        };

        Validate(request, apiVersion: 1).HasErrors.Should().BeFalse();
    }
}
