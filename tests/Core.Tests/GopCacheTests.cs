using System;
using System.Linq;
using NtStreamer.Application.Services;
using NtStreamer.Core.Models;
using Xunit;

namespace NtStreamer.Core.Tests;

/// <summary>
/// Тесты GOP-кеша: ключевая проверка — синхронная обрезка треков по видео-окну
/// и корректное A/V interleaving в Snapshot.
///
/// Трюк с refcount: каждый созданный пакет имеет ref=1 («продьюсерская» ссылка).
/// После <c>Add</c> кеш делает +1. Если сразу освободить продьюсерскую ссылку,
/// то единственным владельцем остаётся кеш: пакет жив (IsDisposed=false), пока он
/// в кеше, и становится IsDisposed=true в момент выкидывания. Это позволяет точно
/// проверять, что именно выкинуто, а что удержано.
/// </summary>
public class GopCacheTests
{
    private const int Vid = 0;
    private const int Aud = 1;

    private static readonly (int, MediaType)[] AvTracks =
        { (Vid, MediaType.Video), (Aud, MediaType.Audio) };

    private static readonly (int, MediaType)[] AudioOnly =
        { (Aud, MediaType.Audio) };

    /// <summary>Создать пакет с ref=1.</summary>
    private static PooledMediaPacket Pkt(int stream, CodecType codec, double tsMs, bool key, long seq = 0)
    {
        var p = PooledMediaPacket.Create(new byte[] { 1, 2, 3 }, codec, stream, TimeSpan.FromMilliseconds(tsMs), key);
        p.SequenceNumber = seq;
        return p;
    }

    private static PooledMediaPacket Video(double tsMs, bool key, long seq = 0)
        => Pkt(Vid, CodecType.H264, tsMs, key, seq);

    private static PooledMediaPacket Audio(double tsMs, long seq = 0)
        => Pkt(Aud, CodecType.AAC, tsMs, key: true, seq); // аудио по конвенции IsKeyPacket=true

    /// <summary>Add + сразу отпустить продьюсерскую ссылку — владельцем остаётся только кеш.</summary>
    private static void Publish(GopCache cache, PooledMediaPacket p)
    {
        cache.Add(p);
        p.ReleaseReference();
    }

    [Fact]
    public void Eviction_DropsOldGop_AndSynchronouslyTrimsAudioInThatWindow()
    {
        using var cache = new GopCache(AvTracks, maxGops: 1);

        var v0 = Video(0, key: true);
        var a0 = Audio(5);
        var v0p = Video(40, key: false);
        var a1 = Audio(45);
        Publish(cache, v0);
        Publish(cache, a0);
        Publish(cache, v0p);
        Publish(cache, a1);

        // Один полный GOP: V0, A0, V0p, A1.
        Assert.Equal(4, cache.Count);

        // Новый keyframe → старый GOP выкидывается, окно сдвигается к ts=100.
        var v1 = Video(100, key: true);
        Publish(cache, v1);

        // Старый видео-GOP и приклеенное к нему аудио (ts<100) удалены синхронно.
        Assert.True(v0.IsDisposed);
        Assert.True(v0p.IsDisposed);
        Assert.True(a0.IsDisposed, "аудио старого окна должно быть выкинуто вместе с видео-GOP");
        Assert.True(a1.IsDisposed, "аудио старого окна должно быть выкинуто вместе с видео-GOP");

        // В кеше остался только новый keyframe.
        Assert.False(v1.IsDisposed);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Eviction_KeepsAudioInsideRetainedWindow()
    {
        using var cache = new GopCache(AvTracks, maxGops: 1);

        Publish(cache, Video(0, key: true));
        Publish(cache, Audio(50));          // окно 0 — будет выкинуто
        Publish(cache, Video(100, key: true)); // окно сдвигается к 100
        var aKept = Audio(150);
        Publish(cache, aKept);              // внутри удержанного окна

        Assert.False(aKept.IsDisposed);

        var snap = cache.Snapshot();
        try
        {
            // Видео ts=100 + аудио ts=150, отсортированы по Timestamp.
            Assert.Equal(2, snap.Length);
            Assert.Equal(TimeSpan.FromMilliseconds(100), snap[0].Timestamp);
            Assert.Equal(MediaType.Video, snap[0].MediaType);
            Assert.Equal(TimeSpan.FromMilliseconds(150), snap[1].Timestamp);
            Assert.Equal(MediaType.Audio, snap[1].MediaType);
        }
        finally
        {
            foreach (var p in snap) p.ReleaseReference();
        }
    }

    [Fact]
    public void Snapshot_MergesTracksByTimestamp_PreservingInterleaving()
    {
        using var cache = new GopCache(AvTracks, maxGops: 2);

        Publish(cache, Video(0, key: true));
        Publish(cache, Audio(10));
        Publish(cache, Video(33, key: false));
        Publish(cache, Audio(40));

        var snap = cache.Snapshot();
        try
        {
            var ts = snap.Select(p => p.Timestamp.TotalMilliseconds).ToArray();
            Assert.Equal(new double[] { 0, 10, 33, 40 }, ts);
        }
        finally
        {
            foreach (var p in snap) p.ReleaseReference();
        }
    }

    [Fact]
    public void Snapshot_IsEmpty_WhenVideoTrackHasNoKeyframeYet()
    {
        using var cache = new GopCache(AvTracks, maxGops: 1);

        var vp = Video(0, key: false); // P-кадр до первого keyframe
        Publish(cache, vp);

        Assert.True(vp.IsDisposed, "P-кадр до keyframe не должен храниться");
        Assert.Equal(0, cache.Count);
        Assert.False(cache.HasKeyFrame);
        Assert.Empty(cache.Snapshot());
    }

    [Fact]
    public void AudioOnly_BehavesAsTimeWindow_AndSnapshotReturnsBuffer()
    {
        using var cache = new GopCache(AudioOnly, maxGops: 1);

        Publish(cache, Audio(0));
        Publish(cache, Audio(20));

        Assert.True(cache.HasKeyFrame); // для аудио-only = «есть данные»
        Assert.Equal(2, cache.Count);

        var snap = cache.Snapshot();
        try
        {
            Assert.Equal(2, snap.Length);
            Assert.Equal(new double[] { 0, 20 }, snap.Select(p => p.Timestamp.TotalMilliseconds));
        }
        finally
        {
            foreach (var p in snap) p.ReleaseReference();
        }
    }

    [Fact]
    public void Snapshot_RefcountIndependentOfCache()
    {
        using var cache = new GopCache(AvTracks, maxGops: 1);

        var v = Video(0, key: true);
        Publish(cache, v);

        var snap = cache.Snapshot();
        Assert.Single(snap);
        // Освобождаем ссылки snapshot — кеш всё ещё держит свою.
        foreach (var p in snap) p.ReleaseReference();

        Assert.False(v.IsDisposed);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void HardCountLimit_DropsWholeGops_AndNeverThrows()
    {
        using var cache = new GopCache(AvTracks, maxGops: 10, maxPackets: 8);

        // 20 одно-пакетных GOP'ов (по одному keyframe).
        for (int i = 0; i < 20; i++)
            Publish(cache, Video(i * 100, key: true, seq: i));

        // Жёсткий лимит по пакетам соблюдён, исключений нет.
        Assert.True(cache.Count <= 8, $"expected <= 8, got {cache.Count}");
        Assert.True(cache.HasKeyFrame);
    }

    [Fact]
    public void Dispose_ReleasesAllHeldPackets()
    {
        var cache = new GopCache(AvTracks, maxGops: 5);

        var v = Video(0, key: true);
        var a = Audio(10);
        Publish(cache, v);
        Publish(cache, a);

        cache.Dispose();

        Assert.True(v.IsDisposed);
        Assert.True(a.IsDisposed);
    }
}
