using NtStreamer.Core;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Tests;

public class MediaTimestampNormalizerTests
{
    [Fact]
    public void EndBeforeSecondTrackIsExplicitFailure()
    {
        using var timeline = new MediaTimestampNormalizer(new[] { 0, 1 });
        timeline.Push(PooledMediaPacket.Create(new byte[1], CodecType.H264, 0, TimeSpan.Zero, true));
        Assert.Throws<InvalidOperationException>(timeline.Complete);
        Assert.False(timeline.TryRead(out _));
    }

    [Fact]
    public void EncoderOutputWithNegativeDecodeTimeDefinesCommonOrigin()
    {
        using var timeline = new MediaTimestampNormalizer(new[] { 0, 1 });
        var video = PooledMediaPacket.Create(new byte[1], CodecType.H264, 0, TimeSpan.FromMilliseconds(40), true);
        video.DecodeTimestamp = TimeSpan.Zero;
        timeline.Push(video);
        timeline.Push(PooledMediaPacket.Create(new byte[1], CodecType.AAC, 1, TimeSpan.FromMilliseconds(-20)));
        timeline.Complete();
        Assert.True(timeline.TryRead(out var first));
        using (first!)
        {
            Assert.Equal(TimeSpan.FromMilliseconds(20), first!.DecodeTimestamp);
            Assert.Equal(TimeSpan.FromMilliseconds(60), first.Timestamp);
        }
        Assert.True(timeline.TryRead(out var second));
        using (second!)
            Assert.Equal(TimeSpan.Zero, second!.Timestamp);
    }

    [Fact]
    public void NegativePresentationTimePreservesCompositionOffset()
    {
        using var timeline = new MediaTimestampNormalizer(new[] { 0 });
        var packet = PooledMediaPacket.Create(new byte[1], CodecType.H264, 0,
            TimeSpan.FromTicks(-768), true);
        packet.DecodeTimestamp = TimeSpan.Zero;
        timeline.Push(packet);
        Assert.True(timeline.TryRead(out var normalized));
        using (normalized!)
        {
            Assert.Equal(TimeSpan.Zero, normalized!.DecodeTimestamp);
            Assert.Equal(TimeSpan.FromTicks(-768), normalized.Timestamp);
        }
    }

    [Fact]
    public void CommonOriginPreservesAudioOffsetAndCompositionOffset()
    {
        using var timeline = new MediaTimestampNormalizer(new[] { 0, 1 });
        var video = PooledMediaPacket.Create(new byte[1], CodecType.H264, 0, TimeSpan.FromMilliseconds(1040), true);
        video.DecodeTimestamp = TimeSpan.FromMilliseconds(1000);
        timeline.Push(video);
        Assert.False(timeline.TryRead(out _));
        timeline.Push(PooledMediaPacket.Create(new byte[1], CodecType.AAC, 1, TimeSpan.FromMilliseconds(980)));
        Assert.True(timeline.TryRead(out var first));
        using (first!)
        {
            Assert.Equal(TimeSpan.FromMilliseconds(20), first!.DecodeTimestamp);
            Assert.Equal(TimeSpan.FromMilliseconds(60), first.Timestamp);
        }
        Assert.True(timeline.TryRead(out var second));
        using (second!)
            Assert.Equal(TimeSpan.Zero, second!.Timestamp);
    }

    [Fact]
    public void MissingTrackCannotGrowStartupBufferWithoutBound()
    {
        using var timeline = new MediaTimestampNormalizer(new[] { 0, 1 }, maxPackets: 1);
        timeline.Push(PooledMediaPacket.Create(new byte[1], CodecType.H264, 0, TimeSpan.Zero, true));
        Assert.Throws<InvalidOperationException>(() => timeline.Push(
            PooledMediaPacket.Create(new byte[1], CodecType.H264, 0, TimeSpan.FromSeconds(1))));
    }
}
