using FluentAssertions;
using NtStreamer.Core.Models;
using NtStreamer.Devices.MediaFoundation;
using Vortice.MediaFoundation;

namespace Devices.Tests;

public class MediaFoundationAudioCodecTests
{
    [Theory]
    [InlineData(32u, 8u, 2u, CodecType.PCM_F32LE)]
    [InlineData(64u, 16u, 2u, CodecType.PCM_F64LE)]
    public void Float_MapsByBits(uint bits, uint blockAlign, uint channels, CodecType expected)
    {
        MediaFoundationDeviceBackend.AudioCodec(AudioFormatGuids.Float, bits, blockAlign, channels).Should().Be(expected);
    }

    [Theory]
    [InlineData(8u, 2u, 2u, CodecType.PCM_U8)]
    [InlineData(16u, 4u, 2u, CodecType.PCM_S16LE)]
    [InlineData(24u, 6u, 2u, CodecType.PCM_S24LE)]
    [InlineData(24u, 8u, 2u, CodecType.PCM_S32LE)]
    [InlineData(32u, 8u, 2u, CodecType.PCM_S32LE)]
    public void Pcm_MapsByBitsAndContainer(uint bits, uint blockAlign, uint channels, CodecType expected)
    {
        MediaFoundationDeviceBackend.AudioCodec(AudioFormatGuids.Pcm, bits, blockAlign, channels).Should().Be(expected);
    }

    [Fact]
    public void Unknown_IsNull()
    {
        MediaFoundationDeviceBackend.AudioCodec(AudioFormatGuids.Pcm, 20, 6, 2).Should().BeNull();
        MediaFoundationDeviceBackend.AudioCodec(AudioFormatGuids.Float, 16, 4, 2).Should().BeNull();
        MediaFoundationDeviceBackend.AudioCodec(AudioFormatGuids.Aac, 16, 4, 2).Should().BeNull();
    }
}
