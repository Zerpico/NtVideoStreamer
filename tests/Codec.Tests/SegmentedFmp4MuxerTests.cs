using FluentAssertions;
using Mp4BoxKit;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Segmented;
using NtStreamer.Core.Models;

namespace Codec.Tests;

public sealed class SegmentedFmp4MuxerTests
{
    private static readonly byte[] Sps = { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 };
    private static readonly byte[] Pps = { 0x68, 0xCE, 0x38, 0x80 };

    private static byte[] AnnexB(byte[] nal) =>
        new byte[] { 0x00, 0x00, 0x00, 0x01 }.Concat(nal).ToArray();

    [Fact]
    public void MuxesVideoAndAudioIntoOneFmp4InitAndMediaSegments()
    {
        var video = new H264Track { Index = 0, TrackId = "v0", TimebaseDen = 90000 };
        video.SetDimensions(640, 360, 25);
        video.TryUpdateFromAccessUnit(AnnexB(Sps).Concat(AnnexB(Pps)).ToArray(), isKeyFrame: true);
        var audio = new OpusTrack
        {
            Index = 1,
            TrackId = "a1",
            TimebaseDen = 48000
        };

        var segments = new List<Fmp4Segment>();
        using (var muxer = new SegmentedFmp4Muxer(
            new MediaTrack[] { video, audio },
            TimeSpan.FromSeconds(1),
            TimeSpan.Zero,
            segment => segments.Add(segment)))
        {
            for (var i = 0; i < 75; i++)
            {
                var dts = TimeSpan.FromMilliseconds(i * 40);
                var isKey = i % 25 == 0;
                var videoPacket = PooledMediaPacket.Create(
                    isKey
                        ? new byte[] { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x08 }
                        : new byte[] { 0x00, 0x00, 0x00, 0x01, 0x41, 0x9A, 0x22, 0x11 },
                    CodecType.H264, 0, dts, isKeyPacket: isKey);
                videoPacket.Duration = TimeSpan.FromMilliseconds(40);
                muxer.WritePacket(videoPacket);
                videoPacket.ReleaseReference();

                if (i % 2 == 0)
                {
                    var audioPacket = PooledMediaPacket.Create(
                        new byte[40], CodecType.OPUS, 1, dts);
                    audioPacket.Duration = TimeSpan.FromMilliseconds(20);
                    muxer.WritePacket(audioPacket);
                    audioPacket.ReleaseReference();
                }
            }
            muxer.Complete();
        }

        segments.Should().NotBeEmpty();
        var init = segments.First(segment => segment.Kind == Fmp4SegmentKind.Initialization);
        var initBytes = init.Data.ToArray();
        Mp4BoxReader.ReadTopLevelBoxTypes(initBytes).Should().Contain(["ftyp", "moov"]);
        System.Text.Encoding.ASCII.GetString(initBytes).Should().Contain("Opus");

        var media = segments.Where(segment => segment.Kind == Fmp4SegmentKind.Media).ToList();
        media.Should().NotBeEmpty();
        foreach (var segment in media)
        {
            var boxes = Mp4BoxReader.ReadTopLevelBoxTypes(segment.Data.ToArray());
            boxes.Should().Contain("moof");
            boxes.Should().Contain("mdat");
        }

        foreach (var segment in segments)
            segment.Dispose();
    }
}
