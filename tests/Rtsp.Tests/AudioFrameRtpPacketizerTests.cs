using FluentAssertions;
using NtStreamer.Core.Models;
using NtStreamer.Rtp;
using NtStreamer.Rtp.Packetizers;

namespace Rtsp.Tests;

/// <summary>
/// Frame-aligned splitting and per-frame timestamp advance for header-less audio
/// (G.711/G.722/G.726/GSM/L16), including the big-endian byte swap RTP L16 requires.
/// </summary>
public class AudioFrameRtpPacketizerTests
{
    private static List<(byte[] Packet, uint Timestamp, bool Marker, int PayloadLen)> Run(
        AudioFrameRtpPacketizer packetizer, byte[] au, uint baseTs = 1000)
    {
        var state = new RtpStreamState(clockRate: 8000, ssrc: 42, initialSequence: 7, baseTimestamp: baseTs);
        var emitted = new List<(byte[], uint, bool, int)>();

        packetizer.Packetize(au, isKeyFrame: false, TimeSpan.Zero, state, span =>
        {
            var bytes = span.ToArray();
            var marker = (bytes[1] & 0x80) != 0;
            var pt = (uint)(bytes[1] & 0x7F);
            var ts = ((uint)bytes[4] << 24) | ((uint)bytes[5] << 16) | ((uint)bytes[6] << 8) | bytes[7];
            emitted.Add((bytes, ts, marker, bytes.Length - RtpHeader.HeaderSize));
            pt.Should().Be(96);
        });

        return emitted;
    }

    private static AudioFrameRtpPacketizer Alaw(int maxPayload = 1400) =>
        new(payloadType: 96, frameBytes: 160, samplesPerFrame: 160, maxPayloadSize: maxPayload);

    [Fact]
    public void SmallAu_PassesThroughAsSingleMarkerPacket()
    {
        var packets = Run(Alaw(), new byte[350]);

        packets.Should().ContainSingle();
        packets[0].PayloadLen.Should().Be(350);
        packets[0].Timestamp.Should().Be(1000);
        packets[0].Marker.Should().BeTrue("marker marks the last packet of the access unit");
    }

    [Fact]
    public void LargeAu_SplitsOnFrameBoundaries_AndAdvancesTimestamp()
    {
        // 1600 B of G.711 = 10 frames of 20 ms; MTU-1400 fits 8 frames per packet (1280 B).
        var packets = Run(Alaw(), new byte[1600]);

        packets.Should().HaveCount(2);
        packets[0].PayloadLen.Should().Be(1280);
        packets[0].Marker.Should().BeFalse();
        packets[0].Timestamp.Should().Be(1000);

        packets[1].PayloadLen.Should().Be(320);
        packets[1].Marker.Should().BeTrue();
        packets[1].Timestamp.Should().Be(1000 + 8 * 160, "the second packet starts 8 frames (1280 samples) later");
    }

    [Fact]
    public void L16LittleEndian_SwapsToNetworkOrderPerSample()
    {
        var packetizer = new AudioFrameRtpPacketizer(
            payloadType: 96, frameBytes: 2, samplesPerFrame: 1, maxPayloadSize: 16, swapByteOrder: true);

        var au = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };
        var packets = Run(packetizer, au);

        // maxPayload = 16 - 12 = 4 bytes → 2 samples per packet.
        packets.Should().HaveCount(2);
        packets[0].PayloadLen.Should().Be(4);
        packets[1].PayloadLen.Should().Be(4);

        packets[0].Packet.Skip(RtpHeader.HeaderSize).Take(4)
            .Should().Equal(0x02, 0x01, 0x04, 0x03);
        packets[1].Packet.Skip(RtpHeader.HeaderSize).Take(4)
            .Should().Equal(0x06, 0x05, 0x08, 0x07);
        packets[1].Timestamp.Should().Be(1000 + 2, "two 16-bit samples advanced the clock by 2");
    }

    [Fact]
    public void SequenceNumbers_ConsecutiveAcrossFragments()
    {
        var state = new RtpStreamState(clockRate: 8000, ssrc: 1, initialSequence: 65534, baseTimestamp: 0);
        var seqs = new List<ushort>();
        // MTU 332 → 2 frames (320 B) per packet: 5 frames of G.711 become 3 packets, verifying the seq wrap.
        Alaw(maxPayload: 332).Packetize(new byte[5 * 160], false, TimeSpan.Zero, state, span =>
        {
            seqs.Add((ushort)((span[2] << 8) | span[3]));
        });

        seqs.Should().Equal((ushort)65534, (ushort)65535, (ushort)0);
    }

    [Fact]
    public void Factory_WiresTelephonyCodecsToFramePacketizer()
    {
        var tracks = new NtStreamer.Core.Models.MediaTrack[]
        {
            new NtStreamer.Codec.Media.PcmTrack(CodecType.PCM_ALAW) { Index = 0, TrackId = "a" },
            new NtStreamer.Codec.Media.G722Track { Index = 0, TrackId = "a" },
            new NtStreamer.Codec.Media.GsmTrack { Index = 0, TrackId = "a" },
            new NtStreamer.Codec.Media.G726Track(3) { Index = 0, TrackId = "a" },
            new NtStreamer.Codec.Media.L16Track(littleEndianSource: true) { Index = 0, TrackId = "a" },
        };

        foreach (var track in tracks)
            RtpPacketizer.Create(track, 97).Should()
                .BeOfType<AudioFrameRtpPacketizer>($"{track.CodecType} must not use the un-splitting generic packetizer");
    }
}
