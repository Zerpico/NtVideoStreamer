using FluentAssertions;
using NtStreamer.Codec.Muxer;
using NtStreamer.Core.Models;
using SharpMP4.Tracks;

namespace Codec.Tests;

/// <summary>
/// VP9 / MPEG-2 / MPEG-4 Part 2 fragmented-MP4 tracks. The .pkts fixtures under Data/
/// are length-prefixed (int32 LE + payload) elementary-stream access units generated
/// with FFmpeg from lavfi testsrc2 (320x240p25, 1s).
/// </summary>
public class Fmp4VideoCodecTrackTests
{
    private const int Width = 320;
    private const int Height = 240;
    private const double Fps = 25.0;

    private static byte[][] LoadPackets(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", fixture);
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        var list = new List<byte[]>();
        while (fs.Position < fs.Length)
            list.Add(br.ReadBytes(br.ReadInt32()));
        return list.ToArray();
    }

    private static byte[] MuxTrack(CodecType codec, byte[][] packets)
    {
        var fragments = new List<byte[]>();
        using (var engine = new Fmp4MuxerEngine(300, fragments.Add))
        {
            engine.InitializeTrack(new TestVideoTrack
            {
                Index = 0,
                TrackId = "v0",
                Codec = codec,
                Width = Width,
                Height = Height,
                FrameRate = Fps,
                TimebaseDen = 90000
            });

            for (int i = 0; i < packets.Length; i++)
            {
                var pkt = PooledMediaPacket.Create(
                    packets[i], codec, streamIndex: 0,
                    TimeSpan.FromSeconds(i / Fps), isKeyPacket: i == 0);
                engine.ProcessPacket(pkt);
            }

            engine.Flush();
        }

        return fragments.SelectMany(f => f).ToArray();
    }

    private static Mp4Box FindFirstSampleEntry(byte[] file, string fourcc)
    {
        var moov = Mp4BoxReader.ReadBoxes(file).First(b => b.Type == "moov");
        var stsd = Mp4BoxReader.FindPath(file, moov, "trak", "mdia", "minf", "stbl", "stsd")
            ?? throw new InvalidOperationException("no stsd");
        return Mp4BoxReader.ReadSampleEntries(file, stsd).First(b => b.Type == fourcc);
    }

    /// <summary>Child boxes of a VisualSampleEntry (78-byte fixed header inside the body).</summary>
    private static List<Mp4Box> SampleEntryChildren(byte[] file, Mp4Box entry) =>
        Mp4BoxReader.ReadBoxes(file, entry.BodyStart + 78, entry.End);

    // ─────────────────────────── VP9 ───────────────────────────

    [Fact]
    public void Vp9Track_ParsesConfigFromFirstKeyFrame()
    {
        var packets = LoadPackets("vp9.pkts");

        var track = new Vp9Track(0, 0, 90000, 3600);
        track.ProcessSample(packets[0], out var output, out var isRap);

        output.Should().BeSameAs(packets[0]);
        isRap.Should().BeTrue("first VP9 frame is a key frame");
        track.Width.Should().Be(Width);
        track.Height.Should().Be(Height);
        track.Profile.Should().Be(0, "libvpx 8-bit 4:2:0 output is profile 0");
        track.BitDepth.Should().Be(8);
    }

    [Fact]
    public void Vp9Track_InitSegmentHasVp09EntryWithVpcC()
    {
        var packets = LoadPackets("vp9.pkts");
        var file = MuxTrack(CodecType.VP9, packets);

        Mp4BoxReader.ReadTopLevelBoxTypes(file).Should().Contain(["ftyp", "moov", "moof", "mdat"]);

        var entry = FindFirstSampleEntry(file, "vp09");
        // VisualSampleEntry: SampleEntry(8) + pre_defined(2)+reserved(2)+pre_defined0[3×uint32](12) => width at +24
        Mp4BoxReader.ReadUInt16(file, entry.BodyStart + 24).Should().Be(Width);
        Mp4BoxReader.ReadUInt16(file, entry.BodyStart + 26).Should().Be(Height);

        var vpcC = SampleEntryChildren(file, entry).Should().ContainSingle(b => b.Type == "vpcC").Subject;
        // FullBox v1: version+flags(4), profile(1), level(1), bitDepth(4)+chroma(3)+range(1), ...
        file[vpcC.BodyStart].Should().Be(1, "vpcC version");
        file[vpcC.BodyStart + 4].Should().Be(0, "profile 0");
        file[vpcC.BodyStart + 5].Should().Be(31, "level");
        (file[vpcC.BodyStart + 6] >> 4).Should().Be(8, "bit depth");
    }

    // ─────────────────────────── MPEG-2 ───────────────────────────

    [Fact]
    public void Mpeg2Track_ParsesDimensionsFromSequenceHeader()
    {
        var packets = LoadPackets("mpeg2.pkts");

        var track = new Mpeg2Track(0, 0, 90000, 3600);
        track.ProcessSample(packets[0], out _, out var isRap);

        isRap.Should().BeTrue("AU starting with a sequence header is a recovery point");
        track.Width.Should().Be(Width, "horizontal_size_value(12) from the sequence header");
        track.Height.Should().Be(Height);
    }

    [Fact]
    public void Mpeg2Track_InitSegmentHasMp4vEntryAndDimensions()
    {
        var init = MuxTrack(CodecType.MPEG2VIDEO, LoadPackets("mpeg2.pkts"));
        var entry = FindFirstSampleEntry(init, "mp4v");
        Mp4BoxReader.ReadUInt16(init, entry.BodyStart + 24).Should().Be(Width);
        Mp4BoxReader.ReadUInt16(init, entry.BodyStart + 26).Should().Be(Height);
    }

    [Fact]
    public void Mpeg2Track_EsdsCarriesMpeg2Oti()
    {
        var init = MuxTrack(CodecType.MPEG2VIDEO, LoadPackets("mpeg2.pkts"));
        var entry = FindFirstSampleEntry(init, "mp4v");
        var esds = SampleEntryChildren(init, entry).Should().ContainSingle(b => b.Type == "esds").Subject;

        var body = init[(esds.BodyStart - 8)..esds.End];
        // DecoderConfigDescriptor: OTI 0x61 (MPEG-2 Main) followed by streamType byte 0x11 (visual << 2 | reserved)
        ContainsBytes(body, [0x61, 0x11]).Should().BeTrue("esds must declare MPEG-2 video OTI with visual streamType");
    }

    // ─────────────────────────── MPEG-4 Part 2 ───────────────────────────

    [Fact]
    public void Mpeg4Track_FirstVolUnitIsRandomAccess()
    {
        var packets = LoadPackets("mpeg4.pkts");

        var track = new Mpeg4Track(Width, Height, 90000, 3600);
        track.ProcessSample(packets[0], out _, out var isRap);
        isRap.Should().BeTrue("AU containing the VOL is a recovery point");

        // A later P-VOP-only unit must not be marked random access.
        var later = packets.Skip(3).First(p => p.Length > 6);
        new Mpeg4Track(Width, Height, 90000, 3600).ProcessSample(later, out _, out var rapLater);
        // Note: streams may repeat VOL periodically; the assertion holds only when no VOL is present.
        if (!ContainsBytes(later, [0x00, 0x00, 0x01, 0xB0]))
            rapLater.Should().BeFalse();
    }

    [Fact]
    public void Mpeg4Track_InitSegmentHasMp4vWithEsds()
    {
        var init = MuxTrack(CodecType.MPEG4, LoadPackets("mpeg4.pkts"));

        Mp4BoxReader.ReadTopLevelBoxTypes(init).Should().Contain(["ftyp", "moov", "moof", "mdat"]);

        var entry = FindFirstSampleEntry(init, "mp4v");
        var esds = SampleEntryChildren(init, entry).Should().ContainSingle(b => b.Type == "esds").Subject;
        var body = init[(esds.BodyStart - 8)..esds.End];
        ContainsBytes(body, [0x20, 0x11]).Should().BeTrue("esds must declare Simple Visual Profile OTI with visual streamType");
    }

    // ─────────────────────────── archive smoke ───────────────────────────

    [Theory]
    [InlineData(CodecType.VP9, "vp9.pkts", "vp9-archive.mp4")]
    [InlineData(CodecType.MPEG2VIDEO, "mpeg2.pkts", "mpeg2-archive.mp4")]
    [InlineData(CodecType.MPEG4, "mpeg4.pkts", "mpeg4-archive.mp4")]
    public void MuxedFiles_AreWellFormedFragments(CodecType codec, string fixture, string outName)
    {
        var file = MuxTrack(codec, LoadPackets(fixture));

        file.LongLength.Should().BeGreaterThan(1000);
        Mp4BoxReader.ReadTopLevelBoxTypes(file).Should().Contain("moov");

        // Drop a playable artifact next to the temp folder for manual ffprobe/Chrome checks.
        var path = Path.Combine(Path.GetTempPath(), "ntstreamer-mux-tests", outName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, file);
    }

    private static bool ContainsBytes(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++)
                if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return true;
        }
        return false;
    }

    private class TestVideoTrack : VideoTrack
    {
        public CodecType Codec { get; set; }
        public override CodecType CodecType => Codec;
        public override string SdpCodecName => Codec.ToString();
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;

        public new int Width { get; set; }
        public new int Height { get; set; }
        public new double FrameRate { get; set; }
    }
}
