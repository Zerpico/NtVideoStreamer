using FluentAssertions;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Media;

namespace Codec.Tests;

public class VideoCodecConfigParserTests
{
    // SPS из libx265: 64x64, Main 10, yuv420p10le
    private static readonly byte[] H265Main10Sps =
    [
        0x42, 0x01, 0x01, 0x02, 0x20, 0x00, 0x00, 0x03, 0x00, 0x90, 0x00, 0x00, 0x03, 0x00, 0x00, 0x03,
        0x00, 0x1E, 0xA0, 0x20, 0x81, 0x04, 0xD9, 0x65, 0x65, 0x4A, 0x4C, 0x2F, 0x01, 0x68, 0x08, 0x00,
        0x00, 0x03, 0x00, 0x08, 0x00, 0x00, 0x03, 0x00, 0x28, 0x40, 0x00
    ];

    // Uncompressed header keyframe из libvpx-vp9: 64x64, Profile 2, 10-bit, 4:2:0
    private static readonly byte[] Vp9Profile2TenBitFrame =
    [
        0x92, 0x49, 0x83, 0x42, 0x00, 0x01, 0xF8, 0x01, 0xFB, 0x03
    ];

    [Fact]
    public void H265DecodeSps_ExposesChromaFormatAndBitDepth()
    {
        var decoded = H265NalParser.H265DecodeSps(
            H265Main10Sps,
            out int profileSpace, out int tierFlag, out int profileIdc, out int levelIdc,
            out int width, out int height, out double fps, out uint compatibilityFlags,
            out int chromaFormatIdc, out int bitDepthLuma, out int bitDepthChroma);

        decoded.Should().BeTrue();
        profileSpace.Should().Be(0);
        profileIdc.Should().Be(2);
        width.Should().Be(64);
        height.Should().Be(64);
        chromaFormatIdc.Should().Be(1);
        bitDepthLuma.Should().Be(10);
        bitDepthChroma.Should().Be(10);
    }

    [Fact]
    public void H265Track_StoresChromaFormatAndBitDepthFromSps()
    {
        var track = new H265Track { Index = 0, TrackId = "v0" };

        track.SetParameterSets(null, H265Main10Sps, null);

        track.ChromaFormatIdc.Should().Be(1);
        track.BitDepthLuma.Should().Be(10);
        track.BitDepthChroma.Should().Be(10);
    }

    [Fact]
    public void Vp9FrameParser_ExposesProfileBitDepthChromaAndRange()
    {
        var parsed = Vp9FrameParser.TryParseKeyFrame(
            Vp9Profile2TenBitFrame, out int width, out int height, out int profile,
            out int bitDepth, out int chromaSubsampling, out bool fullRange);

        parsed.Should().BeTrue();
        width.Should().Be(64);
        height.Should().Be(64);
        profile.Should().Be(2);
        bitDepth.Should().Be(10);
        chromaSubsampling.Should().Be(0);
        fullRange.Should().BeFalse();
    }

    [Fact]
    public void Vp9Track_ParsesKeyFrameConfigWhenDimensionsAreAlreadyKnown()
    {
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.SetDimensions(64, 64, 5);

        track.TryUpdateFromAccessUnit(Vp9Profile2TenBitFrame, isKeyFrame: true).Should().BeTrue();

        track.Profile.Should().Be(2);
        track.BitDepth.Should().Be(10);
        track.ChromaSubsampling.Should().Be(0);
        track.FullRange.Should().BeFalse();
    }
}
