using FluentAssertions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Devices.MediaFoundation;

namespace Devices.Tests;

public class MfVideoFormatsTests
{
    private static Guid Subtype(uint code) => new((int)code, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);

    private static Guid Subtype(string fourCc) =>
        Subtype((uint)(fourCc[0] | (fourCc[1] << 8) | (fourCc[2] << 16) | (fourCc[3] << 24)));

    [Theory]
    [InlineData("NV12", FramePixelFormat.NV12)]
    [InlineData("YUY2", FramePixelFormat.YUYV422)]
    [InlineData("YUYV", FramePixelFormat.YUYV422)]
    [InlineData("IYUV", FramePixelFormat.YUV420P)]
    [InlineData("nv12", FramePixelFormat.NV12)]
    public void RawFourCc(string fourCc, FramePixelFormat expected)
    {
        MfVideoFormats.FromSubtype(Subtype(fourCc)).Should().Be(VideoFormat.Raw(expected));
    }

    [Theory]
    [InlineData("MJPG", CodecType.MJPEG)]
    [InlineData("H264", CodecType.H264)]
    [InlineData("HEVC", CodecType.HEVC)]
    [InlineData("H265", CodecType.HEVC)]
    public void CompressedFourCc(string fourCc, CodecType expected)
    {
        MfVideoFormats.FromSubtype(Subtype(fourCc)).Should().Be(VideoFormat.Compressed(expected));
    }

    [Theory]
    [InlineData(20u, FramePixelFormat.BGR24)]
    [InlineData(21u, FramePixelFormat.BGRA)]
    [InlineData(22u, FramePixelFormat.BGR0)]
    public void D3DFormats(uint code, FramePixelFormat expected)
    {
        MfVideoFormats.FromSubtype(Subtype(code)).Should().Be(VideoFormat.Raw(expected));
    }

    [Fact]
    public void Unknown_IsNull()
    {
        MfVideoFormats.FromSubtype(Subtype(1u)).Should().BeNull();
        MfVideoFormats.FromSubtype(Subtype("ABCD")).Should().BeNull();
    }
}
