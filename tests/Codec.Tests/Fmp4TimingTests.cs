using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Models;

namespace Codec.Tests;

/// <summary>
/// Тайминги fMP4 на реальных особенностях файловых источников: плавающий FPS, паузы
/// перед ключевыми кадрами и соседние кадры с одинаковым DTS (встречается в mkv).
/// </summary>
public class Fmp4TimingTests
{
    // profile_idc=66 (baseline), level_idc=10, 128x96, без VUI.
    private static readonly byte[] Sps = { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 };
    private static readonly byte[] Pps = { 0x68, 0xCE, 0x38, 0x80 };

    private static byte[] AnnexB(byte nalHeader, byte marker) =>
        new byte[] { 0x00, 0x00, 0x00, 0x01, nalHeader, marker };

    private static byte[] Idr(byte marker) => AnnexB(0x65, marker);
    private static byte[] Slice(byte marker) => AnnexB(0x41, marker);

    [Fact]
    public void VariableDtsAndRepeatedDts_ProduceContinuousTimelineSplitAtKeyFrames()
    {
        // Повторы как в 3.mkv: точный дубль IDR (отбрасывается) и IDR+P с одним DTS
        // (P сдвигается на +1 тик). Пауза 1 с перед ключевыми кадрами - как в источнике.
        var packets = new (int DtsMs, byte[] Data, bool Key)[]
        {
            (0, Idr(1), true),
            (39, Slice(2), false),
            (79, Slice(3), false),
            (129, Slice(4), false),
            (139, Slice(5), false),
            (1139, Idr(6), true),
            (1139, Idr(6), true),
            (1139, Slice(7), false),
            (1179, Slice(8), false),
            (1218, Slice(9), false),
            (2218, Idr(10), true),
            (2258, Slice(11), false),
        };

        var segments = new List<byte[]>();
        using (var muxer = new Fmp4Muxer(300, lease => segments.AddBytes(lease)))
        {
            var track = new H264Track { Index = 0, TrackId = "v0", TimebaseNum = 1, TimebaseDen = 90000 };
            track.TryUpdateFromAccessUnit(AnnexB(Sps).Concat(AnnexB(Pps)).ToArray(), isKeyFrame: true);
            muxer.InitializeTrack(track);

            foreach (var (dtsMs, data, key) in packets)
            {
                var packet = PooledMediaPacket.Create(data, CodecType.H264, streamIndex: 0,
                    TimeSpan.FromMilliseconds(dtsMs), isKeyPacket: key);
                muxer.ProcessPacket(packet);
            }

            muxer.Flush();
        }

        var fragments = Fmp4FragmentReader.Read(segments);
        fragments.Select(f => f.Samples.Count).Should().Equal(5, 4, 2);

        fragments.Should().AllSatisfy(f => (f.Samples[0][4] & 0x1F).Should().Be(5,
            "каждый фрагмент начинается с IDR"));

        for (var i = 1; i < fragments.Count; i++)
            fragments[i].BaseMediaDecodeTime.Should().Be(
                fragments[i - 1].BaseMediaDecodeTime + fragments[i - 1].TotalDuration,
                "таймлайн без дыр и наложений");

        fragments.SelectMany(f => f.SampleDurations).Should().Equal(
            3510u, 3600u, 4500u, 900u, 90000u,
            1u, 3599u, 3510u, 90000u,
            3600u, 3600u);
    }

    private static byte[] AnnexB(byte[] nal) => new byte[] { 0x00, 0x00, 0x00, 0x01 }.Concat(nal).ToArray();
}
