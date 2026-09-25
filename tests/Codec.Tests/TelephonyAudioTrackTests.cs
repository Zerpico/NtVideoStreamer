using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;

namespace Codec.Tests;

/// <summary>
/// RTP payload types и SDP media sections для telephony/PCM треков, добавленных для
/// restreaming IP-камер. Статические PT и clock rate из RFC 3551 - это контракт,
/// который парсят внешние плееры, поэтому они зафиксированы тут.
/// </summary>
public class TelephonyAudioTrackTests
{
    [Fact]
    public void G711Tracks_UseRfc3551StaticPayloadTypes()
    {
        var alaw = new PcmTrack(CodecType.PCM_ALAW) { Index = 0, TrackId = "a0" };
        var ulaw = new PcmTrack(CodecType.PCM_MULAW) { Index = 0, TrackId = "a0" };

        alaw.StaticPayloadType.Should().Be(8);
        ulaw.StaticPayloadType.Should().Be(0);
        alaw.SdpCodecName.Should().Be("PCMA");
        ulaw.SdpCodecName.Should().Be("PCMU");
    }

    [Fact]
    public void G722Track_Advertises8kHzClockDespite16kHzAudio()
    {
        var track = new G722Track { Index = 0, TrackId = "a0", TimebaseDen = 8000 };

        track.StaticPayloadType.Should().Be(9);
        track.CodecType.Should().Be(CodecType.ADPCM_G722);
        track.SampleRate.Should().Be(16000, "G.722 carries 16 kHz audio");
        // Фабрика задаёт TimebaseDen; RTP-таймстемп-клок должен остаться 8 кГц (RFC 3551).
        track.BuildSdpMediaSection(9).Should().Contain("a=rtpmap:9 G722/8000");
        track.BuildSdpMediaSection(9).Should().NotContain("G722/8000/", "channel count is implicit mono and must be omitted");
    }

    [Theory]
    [InlineData(2, 16)]
    [InlineData(3, 24)]
    [InlineData(4, 32)]
    [InlineData(5, 40)]
    public void G726Track_NameAndStaticPtFollowRate(int bits, int kilobits)
    {
        var track = new G726Track(bits) { Index = 0, TrackId = "a0" };

        track.CodecType.Should().Be(CodecType.ADPCM_G726);
        track.SdpCodecName.Should().Be($"G726-{kilobits}");
        // RFC 3551 static PT 2 = G726-32 octet-aligned; остальным нужен dynamic PT.
        track.StaticPayloadType.Should().Be(kilobits == 32 ? 2 : null);
        track.BytesPerFrame.Should().Be(160 * bits / 8, "20 ms frame size");
        track.BuildSdpMediaSection(96).Should().Contain($"a=rtpmap:96 G726-{kilobits}/8000");
    }

    [Fact]
    public void G726LittleEndianVariant_AlwaysDynamicPt()
    {
        var track = new G726Track(4, littleEndian: true) { Index = 0, TrackId = "a0" };

        track.CodecType.Should().Be(CodecType.ADPCM_G726LE);
        track.SdpCodecName.Should().Be("G726-32");
        track.StaticPayloadType.Should().BeNull("octet-reversed packing has no static payload type");
    }

    [Fact]
    public void GsmTrack_UsesRfc3551StaticPayloadType3()
    {
        var track = new GsmTrack { Index = 0, TrackId = "a0" };

        track.CodecType.Should().Be(CodecType.GSM);
        track.StaticPayloadType.Should().Be(3);
        GsmTrack.BytesPerFrame.Should().Be(33);
        track.BuildSdpMediaSection(3).Should().Contain("a=rtpmap:3 GSM/8000");
    }

    [Theory]
    [InlineData(false, 11)]
    [InlineData(true, 10)]
    public void L16Track_PayloadTypeEncodesChannelCount(bool stereo, int expectedPt)
    {
        var track = new L16Track(littleEndianSource: true) { Index = 0, TrackId = "a0" };
        track.Configure(8000, stereo ? 2 : 1);

        track.CodecType.Should().Be(CodecType.PCM_S16LE);
        track.StaticPayloadType.Should().Be(expectedPt);
        track.SdpCodecName.Should().Be("L16");
        track.BytesPerFrame.Should().Be(stereo ? 4 : 2);
        track.BuildSdpMediaSection(expectedPt).Should().Contain($"a=rtpmap:{expectedPt} L16/8000/{(stereo ? 2 : 1)}");
    }

    [Fact]
    public void Mp2Track_SharesMpaPayloadFormatWithMp3()
    {
        var track = new Mp3Track(CodecType.MP2) { Index = 0, TrackId = "a0" };
        track.Configure(44100, 2);

        track.CodecType.Should().Be(CodecType.MP2);
        track.SdpCodecName.Should().Be("MPA");
        track.StaticPayloadType.Should().Be(14);
    }

    [Fact]
    public void TrackFactory_CreatesTelephonyTracksWithClockCorrectTimebase()
    {
        TrackFactory.CreateAudioTrack(CodecType.ADPCM_G722, 0, "a", 16000, 1)
            .TimebaseDen.Should().Be(8000);
        TrackFactory.CreateAudioTrack(CodecType.PCM_ALAW, 0, "a", 8000, 1)
            .TimebaseDen.Should().Be(8000);
        TrackFactory.CreateAudioTrack(CodecType.ADPCM_G726, 0, "a", 8000, 1, bitsPerCodedSample: 3)
            .Should().BeOfType<G726Track>()
            .Which.SdpCodecName.Should().Be("G726-24");
        var l16 = TrackFactory.CreateAudioTrack(CodecType.PCM_S16LE, 0, "a", 44100, 2);
        l16.TimebaseDen.Should().Be(44100, "L16 RTP clock equals its sample rate");
        ((L16Track)l16).LittleEndianSource.Should().BeTrue();
    }
}

