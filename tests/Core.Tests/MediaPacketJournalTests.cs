using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using Xunit;

namespace NtStreamer.Core.Tests;

public class MediaPacketJournalTests
{
    [Fact]
    public void BackwardsAudioTimestampDoesNotDiscardNewEpochImmediately()
    {
        using var journal = new MediaPacketJournal(new[] { (1, false) }, 16,
            1024 * 1024, maxDurationMs: 100);
        Publish(journal, 1, 10000);
        var restarted = Publish(journal, 1, 0);
        Publish(journal, 1, 20);

        Assert.False(restarted.IsDisposed);
        using var reader = journal.Attach(new[] { 1 });
        foreach (var expected in new[] { 10000, 0, 20 })
        {
            Assert.Equal(MediaPacketReadResult.Packet, reader.TryRead(out var packet));
            Assert.Equal(expected, packet!.Timestamp.TotalMilliseconds);
            packet.ReleaseReference();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void SteadyStateFanoutDoesNotAllocatePerReader(int readerCount)
    {
        using var journal = Journal();
        using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
            0, TimeSpan.Zero, true);
        var readers = new IMediaPacketReader[readerCount];
        for (var i = 0; i < readers.Length; i++)
        {
            readers[i] = journal.Attach(new[] { 0 });
        }

        try
        {
            for (var i = 0; i < 100; i++)
            {
                PublishAndRead();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                PublishAndRead();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
        }
        finally
        {
            foreach (var reader in readers)
            {
                reader.Dispose();
            }
        }

        void PublishAndRead()
        {
            journal.Append(packet);
            foreach (var reader in readers)
            {
                if (reader.TryRead(out var borrowed) != MediaPacketReadResult.Packet)
                    throw new InvalidOperationException("Reader lost a published packet.");

                borrowed!.ReleaseReference();
            }
        }
    }

    [Fact]
    public void AudioWindowDoesNotOverrunActiveReaderButLimitsNewReaderReplay()
    {
        using var journal = new MediaPacketJournal(new[] { (1, false) }, 16,
            1024 * 1024, maxDurationMs: 100);
        var first = Publish(journal, 1, 0);
        using var active = journal.Attach(new[] { 1 });
        var recent = Publish(journal, 1, 200);
        using var newcomer = journal.Attach(new[] { 1 });

        Assert.False(first.IsDisposed);
        Assert.Equal(MediaPacketReadResult.Packet, newcomer.TryRead(out var latest));
        Assert.Same(recent, latest);
        latest!.ReleaseReference();
        Assert.Equal(MediaPacketReadResult.Packet, active.TryRead(out var old));
        Assert.Same(first, old);
        old!.ReleaseReference();
        Assert.True(first.IsDisposed);
    }

    [Fact]
    public void DetachingAudioReaderReleasesExpiredHistory()
    {
        using var journal = new MediaPacketJournal(new[] { (1, false) }, 16,
            1024 * 1024, maxDurationMs: 100);
        var first = Publish(journal, 1, 0);
        var active = journal.Attach(new[] { 1 });
        Publish(journal, 1, 200);

        active.Dispose();

        Assert.True(first.IsDisposed);
    }

    [Fact]
    public void DetachingReaderReleasesHistoryOutsideStartupWindow()
    {
        using var journal = Journal();
        var first = Publish(journal, 0, 0, true);
        var reader = journal.Attach(new[] { 0 });
        Publish(journal, 0, 5000);
        Publish(journal, 0, 10000, true);
        Assert.False(first.IsDisposed);

        reader.Dispose();

        Assert.True(first.IsDisposed);
        Assert.Equal(MediaPacketReadResult.Closed, reader.TryRead(out _));
    }

    [Fact]
    public void ActiveReaderCanFinishLongGopWhileNewReaderStartsAtLatestKeyframe()
    {
        using var journal = Journal();
        Publish(journal, 0, 0, true);
        using var active = journal.Attach(new[] { 0 });
        Publish(journal, 0, 5000);
        Publish(journal, 0, 10000, true);
        using var newcomer = journal.Attach(new[] { 0 });

        foreach (var expected in new[] { 0, 5000, 10000 })
        {
            Assert.Equal(MediaPacketReadResult.Packet, active.TryRead(out var packet));
            Assert.Equal(expected, packet!.Timestamp.TotalMilliseconds);
            packet.ReleaseReference();
        }

        Assert.Equal(MediaPacketReadResult.Packet, newcomer.TryRead(out var latest));
        Assert.Equal(10000, latest!.Timestamp.TotalMilliseconds);
        latest.ReleaseReference();
    }

    [Fact]
    public void NewKeyframeDoesNotImmediatelyOverrunActiveReader()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 16,
            1024 * 1024);
        var first = Publish(journal, 0, 0, true);
        var existing = journal.Attach(new[] { 0 });
        var next = Publish(journal, 0, 40, true);
        var newcomer = journal.Attach(new[] { 0 });

        Assert.Equal(MediaPacketReadResult.Packet, existing.TryRead(out var oldPacket));
        Assert.Same(first, oldPacket);
        oldPacket!.ReleaseReference();
        Assert.Equal(MediaPacketReadResult.Packet, newcomer.TryRead(out var newPacket));
        Assert.Same(next, newPacket);
        newPacket!.ReleaseReference();
    }

    [Fact]
    public async Task ConcurrentCloseAndPublicationReleaseEveryProducerReference()
    {
        var journal = Journal(32);
        var packets = new PooledMediaPacket[1000];
        using var begin = new ManualResetEventSlim();
        var producer = Task.Run(() =>
        {
            begin.Wait();
            for (var i = 0; i < 1000; i++)
            {
                var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.AAC,
                    1, TimeSpan.FromMilliseconds(i));
                packets[i] = packet;
                try
                {
                    journal.Append(packet);
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    packet.ReleaseReference();
                }
            }
        });
        var close = Task.Run(() =>
        {
            begin.Wait();
            journal.Dispose();
        });

        begin.Set();
        await Task.WhenAll(producer, close).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.All(packets, packet => Assert.True(packet.IsDisposed));
        var cursorCreation = () => journal.Attach(new[] { 1 });
        Assert.Throws<ObjectDisposedException>(cursorCreation);
    }

    [Fact]
    public void DisposeReleasesHistoryButNotAnOutstandingReadReference()
    {
        var journal = Journal();
        var packet = Publish(journal, 0, 0, true);
        var cursor = journal.Attach(new[] { 0 });
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var borrowed));

        journal.Dispose();
        journal.Dispose();

        Assert.False(packet.IsDisposed);
        Assert.Equal(MediaPacketReadResult.Closed, journal.TryRead(cursor, out _));
        borrowed!.ReleaseReference();
        Assert.True(packet.IsDisposed);
    }

    [Fact]
    public void AudioOnlyHistoryIsBoundedByDecodeTimeWindow()
    {
        using var journal = new MediaPacketJournal(new[] { (1, false) }, 16,
            1024 * 1024, maxDurationMs: 100);
        var old = Publish(journal, 1, 0);
        var retained = Publish(journal, 1, 100);
        Publish(journal, 1, 150);

        Assert.True(old.IsDisposed);
        Assert.False(retained.IsDisposed);
        var cursor = journal.Attach(new[] { 1 });
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
        Assert.Same(retained, packet);
        packet!.ReleaseReference();
    }

    [Fact]
    public async Task PublicationBetweenEmptyReadAndWaitDoesNotLoseWakeup()
    {
        using var journal = Journal();
        var cursor = journal.Attach(new[] { 1 });
        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(cursor, out _));

        Publish(journal, 1, 0);

        Assert.True(journal.WaitForDataAsync(cursor).IsCompletedSuccessfully);
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
        packet!.ReleaseReference();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task OnePublicationWakesAllWaitingReaders()
    {
        using var journal = Journal();
        var first = journal.Attach(new[] { 1 });
        var second = journal.Attach(new[] { 1 });
        var firstWait = journal.WaitForDataAsync(first).AsTask();
        var secondWait = journal.WaitForDataAsync(second).AsTask();
        Assert.False(firstWait.IsCompleted);
        Assert.False(secondWait.IsCompleted);

        Publish(journal, 1, 0);

        await Task.WhenAll(firstWait, secondWait).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CancellingOneReaderDoesNotCancelOthers()
    {
        using var journal = Journal();
        using var cancellation = new CancellationTokenSource();
        var first = journal.Attach(new[] { 1 });
        var second = journal.Attach(new[] { 1 });
        var firstWait = journal.WaitForDataAsync(first, cancellation.Token).AsTask();
        var secondWait = journal.WaitForDataAsync(second).AsTask();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstWait);
        Assert.False(secondWait.IsCompleted);
        Publish(journal, 1, 0);
        await secondWait.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task DisposalWakesWaitingReaderWithClosedResult()
    {
        var journal = Journal();
        var cursor = journal.Attach(new[] { 1 });
        var wait = journal.WaitForDataAsync(cursor).AsTask();

        journal.Dispose();

        await wait.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(MediaPacketReadResult.Closed, journal.TryRead(cursor, out _));
    }

    [Fact]
    public void SteadyStateAppendAndReadDoNotAllocateManagedMemory()
    {
        using var journal = Journal();
        using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
            0, TimeSpan.Zero, isKeyPacket: true);
        var cursor = journal.Attach(new[] { 0 });

        for (var i = 0; i < 100; i++)
        {
            AppendAndRead();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            AppendAndRead();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);

        void AppendAndRead()
        {
            journal.Append(packet);
            var result = journal.TryRead(cursor, out var borrowed);
            if (result != MediaPacketReadResult.Packet)
                throw new InvalidOperationException($"Unexpected read result: {result}.");

            borrowed!.ReleaseReference();
        }
    }

    [Fact]
    public void NewGopReleasesPreviousGroupIncludingInterleavedAudio()
    {
        using var journal = Journal();
        var key = Publish(journal, 0, 0, true);
        var audio = Publish(journal, 1, 1);
        var dependent = Publish(journal, 0, 2);
        var nextKey = Publish(journal, 0, 3, true);

        Assert.True(key.IsDisposed);
        Assert.True(audio.IsDisposed);
        Assert.True(dependent.IsDisposed);
        Assert.False(nextKey.IsDisposed);
    }

    [Fact]
    public void SnapshotAttachStartsFromOldestRetainedKeyFrame()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 64, 1024 * 1024,
            maxGops: MediaPacketJournal.MinimumSnapshotKeyFrameStarts);
        Publish(journal, 0, 0, true);
        Publish(journal, 0, 10, true);
        Publish(journal, 0, 20, true);
        var latestKey = Publish(journal, 0, 30, true);
        Publish(journal, 0, 40);

        using var latest = journal.Attach(new[] { 0 });
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(latest, out var latestPacket));
        Assert.Same(latestKey, latestPacket);
        latestPacket!.ReleaseReference();

        using var snapshot = journal.Attach(new[] { 0 }, MediaSubscriberStartupMode.Snapshot);
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(snapshot, out var first));
        Assert.Equal(10, first!.Timestamp.TotalMilliseconds);
        first.ReleaseReference();
    }

    [Fact]
    public void SnapshotAttachUsesLastThreeRetainedKeyFrameStarts()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 64, 1024 * 1024,
            maxGops: 5);
        Publish(journal, 0, 0, true);
        Publish(journal, 0, 10, true);
        Publish(journal, 0, 20, true);
        Publish(journal, 0, 30, true);
        Publish(journal, 0, 40, true);
        Publish(journal, 0, 50);

        using var snapshot = journal.Attach(new[] { 0 }, MediaSubscriberStartupMode.Snapshot);
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(snapshot, out var first));
        Assert.Equal(20, first!.Timestamp.TotalMilliseconds);
        first.ReleaseReference();
    }

    [Fact]
    public void LatestKeyFrameAudioOnlyOnVideoChannelStartsAtLatestVideoKeyFrame()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true), (1, false) }, 64,
            1024 * 1024, maxGops: MediaPacketJournal.MinimumSnapshotKeyFrameStarts);
        Publish(journal, 0, 0, true);
        Publish(journal, 1, 1);
        Publish(journal, 0, 10, true);
        Publish(journal, 1, 11);
        Publish(journal, 0, 20, true);
        var liveAudio = Publish(journal, 1, 21);
        Publish(journal, 0, 22);

        using var audioOnly = journal.Attach(new[] { 1 });
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(audioOnly, out var packet));
        Assert.Same(liveAudio, packet);
        packet!.ReleaseReference();
        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(audioOnly, out _));
    }

    [Fact]
    public void AudioReplayFollowsSelectedVideoStartAcrossMultipleVideoTracks()
    {
        using var journal = new MediaPacketJournal(
            new[] { (0, true), (1, false), (2, true) }, 64, 1024 * 1024,
            maxGops: MediaPacketJournal.MinimumSnapshotKeyFrameStarts);
        Publish(journal, 0, 0, true);
        Publish(journal, 1, 1);
        Publish(journal, 2, 5, true);
        Publish(journal, 0, 10);
        Publish(journal, 1, 11);

        using var cursor = journal.Attach(new[] { 0, 1 });
        foreach (var (track, timestamp) in new[] { (0, 0), (1, 1), (0, 10), (1, 11) })
        {
            Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
            Assert.Equal(track, packet!.StreamIndex);
            Assert.Equal(timestamp, packet.Timestamp.TotalMilliseconds);
            packet.ReleaseReference();
        }

        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(cursor, out _));
    }

    [Fact]
    public void RetainedGopCountKeepsTwoGroupsUntilThirdStarts()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 16, 1024 * 1024,
            maxGops: 2);
        var first = Publish(journal, 0, 0, true);
        var second = Publish(journal, 0, 1, true);
        Assert.False(first.IsDisposed);

        Publish(journal, 0, 2, true);

        Assert.True(first.IsDisposed);
        Assert.False(second.IsDisposed);
    }

    [Fact]
    public void EvictedKeyframeIsNotUsedAsReplayEntryPoint()
    {
        using var journal = Journal(2);
        Publish(journal, 0, 0, true);
        Publish(journal, 0, 1);
        Publish(journal, 0, 2);
        var cursor = journal.Attach(new[] { 0 });

        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(cursor, out _));
        Publish(journal, 0, 3);
        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(cursor, out _));
        Publish(journal, 0, 4, true);
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
        Assert.True(packet!.IsKeyPacket);
        packet.ReleaseReference();
    }

    [Fact]
    public void AvReplayDoesNotIncludeAudioBeforeSelectedVideoStart()
    {
        using var journal = Journal();
        Publish(journal, 1, 0);
        Publish(journal, 0, 10, true);
        Publish(journal, 1, 20);
        var cursor = journal.Attach(new[] { 0, 1 });

        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
        Assert.Equal(0, packet!.StreamIndex);
        Assert.Equal(10, packet.Timestamp.TotalMilliseconds);
        packet.ReleaseReference();
    }

    [Fact]
    public void SelectedVideoTracksHaveIndependentEntryPoints()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true), (2, true) }, 16, 1024 * 1024);
        PublishVideo(0, 0, true);
        PublishVideo(2, 1, false);
        PublishVideo(0, 2, false);
        PublishVideo(2, 3, true);
        var cursor = journal.Attach(new[] { 0, 2 });

        foreach (var expected in new[] { 0, 2, 3 })
        {
            Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
            Assert.Equal(expected, packet!.Timestamp.TotalMilliseconds);
            packet.ReleaseReference();
        }

        void PublishVideo(int track, int timestamp, bool key)
        {
            var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                track, TimeSpan.FromMilliseconds(timestamp), key);
            journal.Append(packet);
            packet.ReleaseReference();
        }
    }

    [Fact]
    public async Task ConcurrentPublicationAndReadingDoNotLoseOrDuplicatePackets()
    {
        const int packetCount = 2000;
        using var journal = Journal(packetCount);
        var cursor = journal.Attach(new[] { 1 });
        var producer = Task.Run(() =>
        {
            for (var i = 0; i < packetCount; i++)
                Publish(journal, 1, i);
        });

        var received = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (received < packetCount)
        {
            timeout.Token.ThrowIfCancellationRequested();
            var result = journal.TryRead(cursor, out var packet);
            if (result == MediaPacketReadResult.Empty)
            {
                await Task.Yield();
                continue;
            }

            Assert.Equal(MediaPacketReadResult.Packet, result);
            Assert.Equal(received++, packet!.Timestamp.TotalMilliseconds);
            packet.ReleaseReference();
        }

        await producer;
        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(cursor, out _));
    }

    private static MediaPacketJournal Journal(int capacity = 16) =>
        new(new[] { (0, true), (1, false) }, capacity, 1024 * 1024);

    private static PooledMediaPacket Publish(MediaPacketJournal journal, int track, int timestamp, bool key = false)
    {
        var packet = PooledMediaPacket.Create(new byte[] { 1 },
            track == 0 ? CodecType.H264 : CodecType.AAC, track,
            TimeSpan.FromMilliseconds(timestamp), key);
        journal.Append(packet);
        packet.ReleaseReference();
        return packet;
    }

    [Fact]
    public void ReplayAndLiveSharePublicationOrder_NotPresentationOrder()
    {
        using var journal = Journal();
        Publish(journal, 0, 40, true);
        Publish(journal, 1, 45);
        var cursor = journal.Attach(new[] { 0, 1 });
        Publish(journal, 0, 20);
        foreach (var expected in new[] { 40, 45, 20 })
        {
            Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var packet));
            Assert.Equal(expected, packet!.Timestamp.TotalMilliseconds);
            packet.ReleaseReference();
        }
        Assert.Equal(MediaPacketReadResult.Empty, journal.TryRead(cursor, out _));
    }

    [Fact]
    public void MissingStartWaitsForKeyframe_WithoutBlockingAudio()
    {
        using var journal = Journal();
        var cursor = journal.Attach(new[] { 0, 1 });
        Publish(journal, 0, 0);
        Publish(journal, 1, 10);
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var audio));
        Assert.Equal(10, audio!.Timestamp.TotalMilliseconds);
        audio.ReleaseReference();

        Publish(journal, 0, 20, true);
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(cursor, out var video));
        Assert.Equal(20, video!.Timestamp.TotalMilliseconds);
        video.ReleaseReference();
    }

    [Fact]
    public void EvictionReportsOverrun_AndBorrowedPacketSurvives()
    {
        using var journal = Journal(2);
        var first = Publish(journal, 0, 0, true);
        var slow = journal.Attach(new[] { 0 });
        var fast = journal.Attach(new[] { 0 });
        Assert.Equal(MediaPacketReadResult.Packet, journal.TryRead(fast, out var borrowed));
        Publish(journal, 0, 1);
        Publish(journal, 0, 2);
        Assert.Equal(MediaPacketReadResult.Overrun, journal.TryRead(slow, out _));
        Assert.False(first.IsDisposed);
        borrowed!.ReleaseReference();
        Assert.True(first.IsDisposed);
    }
}
