using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Media;
using NtStreamer.Rtmp.Protocol;

namespace Rtmp.Tests;

public class RtmpMediaPayloadWriterTests
{
    private static readonly byte[] Sps = [0x67, 0x64, 0x00, 0x1F];
    private static readonly byte[] Pps = [0x68, 0xEE];

    [Fact]
    public void Write_H264KeyPacket_EmitsSequenceHeaderThenFrame()
    {
        var track = VideoTrack();
        var writer = new RtmpMediaPayloadWriter(track, null);
        var packet = PooledMediaPacket.Create([0, 0, 0, 1, 0x65, 1, 2, 3], CodecType.H264, 0, TimeSpan.Zero, isKeyPacket: true);
        var messages = new List<(byte Type, uint Csid, uint Ts, byte[] Payload)>();

        writer.Write(packet, (type, csid, ts, payload) => messages.Add((type, csid, ts, payload.ToArray())));

        messages.Should().HaveCount(2);
        messages[0].Csid.Should().Be(5);
        messages[0].Payload[0].Should().Be(0x17);
        messages[0].Payload[1].Should().Be(0x00);
        messages[1].Payload[0].Should().Be(0x17);
        messages[1].Payload[1].Should().Be(0x01);
        messages[1].Payload[5..9].Should().Equal(0, 0, 0, 4);
        messages[1].Payload[9..].Should().Equal(0x65, 1, 2, 3);
    }

    [Fact]
    public void Write_SkipsVideoUntilKeyframe()
    {
        var writer = new RtmpMediaPayloadWriter(VideoTrack(), null);
        var inter = PooledMediaPacket.Create([0, 0, 1, 0x41, 9], CodecType.H264, 0, TimeSpan.Zero);

        var count = 0;
        writer.Write(inter, (_, _, _, _) => count++);

        count.Should().Be(0);
    }

    [Fact]
    public void Write_Aac_StripsAdtsAndUsesTrackFlags()
    {
        var track = new AACTrack { Index = 1, TrackId = "a1" };
        track.Configure(48000, 1, [0x11, 0x90]);
        var writer = new RtmpMediaPayloadWriter(null, track);
        var packet = PooledMediaPacket.Create([0xFF, 0xF1, 0x00, 0x00, 0x00, 0x00, 0x00, 1, 2], CodecType.AAC, 1, TimeSpan.Zero);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0].Should().Equal(0xAE, 0x00, 0x11, 0x90);
        messages[1].Should().Equal(0xAE, 0x01, 1, 2);
    }

    [Fact]
    public void Write_AdtsWithCrc_StripsNineBytes()
    {
        var track = new AACTrack { Index = 1, TrackId = "a1" };
        track.Configure(44100, 2, [0x12, 0x10]);
        var writer = new RtmpMediaPayloadWriter(null, track);
        var packet = PooledMediaPacket.Create(
            [0xFF, 0xF0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 7, 8], CodecType.AAC, 1, TimeSpan.Zero);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages[^1].Should().Equal(0xAF, 0x01, 7, 8);
    }

    [Fact]
    public void Write_WritesCompositionTimeOffset()
    {
        var writer = new RtmpMediaPayloadWriter(VideoTrack(), null);
        var key = PooledMediaPacket.Create([0, 0, 1, 0x65, 1], CodecType.H264, 0, TimeSpan.Zero, isKeyPacket: true);
        writer.Write(key, (_, _, _, _) => { });

        var packet = PooledMediaPacket.Create([0, 0, 1, 0x41, 2], CodecType.H264, 0,
            TimeSpan.FromMilliseconds(100));
        packet.DecodeTimestamp = TimeSpan.FromMilliseconds(90);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().ContainSingle();
        messages[0][2..5].Should().Equal(0, 0, 0x0A);
        messages[0][0].Should().Be(0x27);
    }

    [Fact]
    public void Write_ResendsSequenceHeaderWhenConfigChanges()
    {
        var track = VideoTrack();
        var writer = new RtmpMediaPayloadWriter(track, null);
        var frame = new byte[] { 0, 0, 1, 0x65, 1 };
        writer.Write(PooledMediaPacket.Create(frame, CodecType.H264, 0, TimeSpan.Zero, true), (_, _, _, _) => { });

        track.SetParameterSets([0x67, 0x64, 0x00, 0x28], [0x68, 0xEE, 0x3C]);
        var messages = new List<byte[]>();
        writer.Write(PooledMediaPacket.Create(frame, CodecType.H264, 0, TimeSpan.FromMilliseconds(40), true),
            (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0][1].Should().Be(0x00);
        messages[1][1].Should().Be(0x01);
    }

    [Fact]
    public void Write_IgnoresUnsupportedTracks()
    {
        var writer = new RtmpMediaPayloadWriter(null, null);
        var packet = PooledMediaPacket.Create([1, 2, 3], CodecType.H264, 0, TimeSpan.Zero, true);

        writer.Write(packet, (_, _, _, _) => throw new InvalidOperationException()).Should().BeFalse();
    }

    [Fact]
    public void Write_H265KeyPacket_EmitsEnhancedSequenceHeaderThenFrame()
    {
        var track = new H265Track { Index = 0, TrackId = "v0" };
        track.SetParameterSets(
            [0x40, 0x01, 0x0C],
            [0x42, 0x01, 0x01, 0x60, 0, 0, 0, 0x90, 0, 0, 0, 0, 0, 0x5A],
            [0x44, 0x01, 0xC0]);
        var writer = new RtmpMediaPayloadWriter(track, null);
        var packet = PooledMediaPacket.Create([0, 0, 1, 0x26, 1, 2, 3], CodecType.HEVC, 0, TimeSpan.Zero, true);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0][0].Should().Be(0x90);
        messages[0][1..5].Should().Equal("hvc1"u8.ToArray());
        messages[0][5].Should().Be(0x01); // HEVCDecoderConfigurationRecord.version
        messages[1][0].Should().Be(0x91);
        messages[1][1..5].Should().Equal("hvc1"u8.ToArray());
        messages[1][8..12].Should().Equal(0, 0, 0, 4);
    }

    [Fact]
    public void Write_H265TenBit_EmitsAccurateHvccChromaAndBitDepth()
    {
        byte[] sps =
        [
            0x42, 0x01, 0x01, 0x02, 0x20, 0x00, 0x00, 0x03, 0x00, 0x90, 0x00, 0x00, 0x03, 0x00, 0x00, 0x03,
            0x00, 0x1E, 0xA0, 0x20, 0x81, 0x04, 0xD9, 0x65, 0x65, 0x4A, 0x4C, 0x2F, 0x01, 0x68, 0x08, 0x00,
            0x00, 0x03, 0x00, 0x08, 0x00, 0x00, 0x03, 0x00, 0x28, 0x40, 0x00
        ];
        var track = new H265Track { Index = 0, TrackId = "v0" };
        track.SetParameterSets([0x40, 0x01, 0x0C], sps, [0x44, 0x01, 0xC0]);
        var writer = new RtmpMediaPayloadWriter(track, null);
        var packet = PooledMediaPacket.Create([0, 0, 1, 0x26, 1, 2, 3], CodecType.HEVC, 0, TimeSpan.Zero, true);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0][5 + 16].Should().Be(0xFD); // chroma_format_idc = 1 (4:2:0)
        messages[0][5 + 17].Should().Be(0xFA); // bit_depth_luma_minus8 = 2
        messages[0][5 + 18].Should().Be(0xFA); // bit_depth_chroma_minus8 = 2
    }

    [Fact]
    public void Write_Vp9TenBit_EmitsAccurateConfig()
    {
        var track = new NtStreamer.Codec.Media.Vp9Track { Index = 0, TrackId = "v0" };
        track.SetDimensions(64, 64, 5);
        byte[] keyFrame = [0x92, 0x49, 0x83, 0x42, 0x00, 0x01, 0xF8, 0x01, 0xFB, 0x03];
        track.TryUpdateFromAccessUnit(keyFrame, isKeyFrame: true).Should().BeTrue();
        var writer = new RtmpMediaPayloadWriter(track, null);
        var packet = PooledMediaPacket.Create(keyFrame, CodecType.VP9, 0, TimeSpan.Zero, true);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0][5].Should().Be(2);    // profile
        messages[0][7].Should().Be(0xA0); // bitDepth=10, chromaSubsampling=0, fullRange=false
    }

    [Fact]
    public void Write_Vp9KeyPacket_EmitsVp09SequenceAndRawFrame()
    {
        var track = new Vp9Track { Index = 0, TrackId = "v0" };
        track.SetDimensions(640, 480, 25);
        var writer = new RtmpMediaPayloadWriter(track, null);
        var frame = new byte[] { 0x82, 0x49, 0x83, 0x42, 1, 2 };
        var packet = PooledMediaPacket.Create(frame, CodecType.VP9, 0, TimeSpan.Zero, true);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0][0].Should().Be(0x90);
        messages[0][1..5].Should().Equal("vp09"u8.ToArray());
        messages[0][5].Should().Be(0); // profile
        messages[1][0].Should().Be(0x91);
        messages[1][1..5].Should().Equal("vp09"u8.ToArray());
        messages[1][5..].Should().Equal(frame);
    }

    [Fact]
    public void Write_Opus_EmitsOpusHeadAndFrames()
    {
        var track = new OpusTrack { Index = 1, TrackId = "a1" };
        track.Configure(48000, 2);
        var writer = new RtmpMediaPayloadWriter(null, track);
        var packet = PooledMediaPacket.Create([0xF8, 0xFF, 0xFE], CodecType.OPUS, 1, TimeSpan.Zero);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().HaveCount(2);
        messages[0][0].Should().Be(0x90);
        messages[0][1..5].Should().Equal("Opus"u8.ToArray());
        messages[0][5..13].Should().Equal("OpusHead"u8.ToArray());
        messages[0][14].Should().Be(2); // channels
        messages[1][0].Should().Be(0x91);
        messages[1][1..5].Should().Equal("Opus"u8.ToArray());
        messages[1][5..].Should().Equal(0xF8, 0xFF, 0xFE);
    }

    [Fact]
    public void Write_Mp3_UsesClassicSoundFormat()
    {
        var track = new Mp3Track(CodecType.MP3) { Index = 1, TrackId = "a1" };
        track.Configure(44100, 2);
        var writer = new RtmpMediaPayloadWriter(null, track);
        var packet = PooledMediaPacket.Create([0xFF, 0xFB, 1, 2], CodecType.MP3, 1, TimeSpan.Zero);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().ContainSingle();
        messages[0][0].Should().Be(0x2F); // MP3, 44 kHz, 16 bit, stereo
        messages[0][1..].Should().Equal(0xFF, 0xFB, 1, 2);
    }

    [Fact]
    public void Write_G711_UsesClassicSoundFormat()
    {
        var track = new PcmTrack(CodecType.PCM_ALAW) { Index = 1, TrackId = "a1" };
        track.Configure(8000, 1);
        var writer = new RtmpMediaPayloadWriter(null, track);
        var packet = PooledMediaPacket.Create([0x11, 0x22], CodecType.PCM_ALAW, 1, TimeSpan.Zero);
        var messages = new List<byte[]>();

        writer.Write(packet, (_, _, _, payload) => messages.Add(payload.ToArray()));

        messages.Should().ContainSingle();
        messages[0][0].Should().Be(0x72); // G.711 A-law, 5.5/8 kHz, 16 bit, mono
        messages[0][1..].Should().Equal(0x11, 0x22);
    }

    private static H264Track VideoTrack()
    {
        var track = new H264Track { Index = 0, TrackId = "v0" };
        track.SetParameterSets(Sps, Pps);
        return track;
    }
}
