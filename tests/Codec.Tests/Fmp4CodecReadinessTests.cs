using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Models;

namespace Codec.Tests;

public class Fmp4CodecReadinessTests
{
    [Fact]
    public void FlushWithIncompleteStartupReportsFailureAndReleasesStartup()
    {
        var segments = new List<byte[]>();
        using var muxer = new Fmp4Muxer(500, lease => segments.AddBytes(lease));
        muxer.InitializeTrack(new OpusTrack { Index = 0, TrackId = "a0" });
        muxer.InitializeTrack(new OpusTrack { Index = 1, TrackId = "a1" });
        using var packet = PooledMediaPacket.Create(new byte[] { 0xF8, 0xFF, 0xFE },
            CodecType.OPUS, 0, TimeSpan.Zero);
        muxer.ProcessPacket(packet);

        Assert.Throws<NtStreamer.Core.MediaTimelineException>(muxer.Flush);
        muxer.Flush(); // Завершение после ошибки идемпотентно.
        Assert.Empty(segments);
    }

    [Fact]
    public void DisposeWithIncompleteStartupDoesNotReportInputFailure()
    {
        var segments = new List<byte[]>();
        var muxer = new Fmp4Muxer(500, lease => segments.AddBytes(lease));
        muxer.InitializeTrack(new OpusTrack { Index = 0, TrackId = "a0" });
        muxer.InitializeTrack(new OpusTrack { Index = 1, TrackId = "a1" });
        using var packet = PooledMediaPacket.Create(new byte[] { 0xF8, 0xFF, 0xFE },
            CodecType.OPUS, 0, TimeSpan.Zero);
        muxer.ProcessPacket(packet);

        muxer.Dispose();
        muxer.Dispose();
        muxer.Flush();
        Assert.Empty(segments);
    }

    [Fact]
    public void FlushWithoutPacketsIsValid()
    {
        using var muxer = new Fmp4Muxer(500, _ => { });
        muxer.InitializeTrack(new OpusTrack { Index = 0, TrackId = "a0" });
        muxer.Flush();
    }

    [Fact]
    public void EarlierSecondTrackDoesNotProduceNegativeDecodeTime()
    {
        var segments = new List<byte[]>();
        using var muxer = new Fmp4Muxer(500, lease => segments.AddBytes(lease));
        muxer.InitializeTrack(new OpusTrack { Index = 0, TrackId = "a0" });
        muxer.InitializeTrack(new OpusTrack { Index = 1, TrackId = "a1" });
        using var first = PooledMediaPacket.Create(new byte[] { 0xF8, 0xFF, 0xFE },
            CodecType.OPUS, 0, TimeSpan.FromSeconds(1));
        using var earlier = PooledMediaPacket.Create(new byte[] { 0xF8, 0xFF, 0xFE },
            CodecType.OPUS, 1, TimeSpan.FromMilliseconds(980));
        muxer.ProcessPacket(first);
        Assert.Empty(segments);
        muxer.ProcessPacket(earlier);
        muxer.Flush();
        Assert.NotEmpty(segments);
    }

    [Fact]
    public void ConfiguredVideoProvidesCodecBeforeFirstPacketWithoutEmittingInit()
    {
        var segments = new List<byte[]>();
        using var muxer = new Fmp4Muxer(500, lease => segments.AddBytes(lease));
        var track = new H264Track { Index = 0, TrackId = "v0" };
        track.SetParameterSets(new byte[] { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 },
            new byte[] { 0x68, 0xCE, 0x38, 0x80 });
        muxer.InitializeTrack(track);

        Assert.Equal("avc1.42000a", muxer.TryGetCodecString());
        Assert.Empty(segments);
    }

    [Fact]
    public void MissingSelectedVideoConfigurationDoesNotReturnAudioOnlyCodec()
    {
        using var muxer = new Fmp4Muxer(500, _ => { });
        muxer.InitializeTrack(new OpusTrack { Index = 1, TrackId = "a1" });
        muxer.InitializeTrack(new H264Track { Index = 0, TrackId = "v0" });

        Assert.Null(muxer.TryGetCodecString());
    }
}
