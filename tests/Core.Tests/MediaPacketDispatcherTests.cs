using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Core.Tests;

public class MediaPacketDispatcherTests
{
    [Fact]
    public async Task LastDetachReleasesCursorWithoutAnotherPublication()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 128, 4096);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        for (var iteration = 0; iteration < 100; iteration++)
        {
            var reader = dispatcher.Attach(new[] { 0 }, 128);
            Assert.True(dispatcher.HasJournalCursor);
            reader.Dispose();
            Assert.False(dispatcher.HasJournalCursor);
            await Task.Yield();
        }

        using var resumed = dispatcher.Attach(new[] { 0 }, 128);
        using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
            0, TimeSpan.Zero, true);
        journal.Append(packet);
        await resumed.WaitForDataAsync(timeout.Token);
        Assert.Equal(MediaPacketReadResult.Packet, resumed.TryRead(out var received));
        received!.ReleaseReference();
        Assert.False(dispatcher.Completion.IsCompleted);
    }

    [Fact]
    public void ReplayByteLimitReportsOverrun()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 16, 4096);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var packet = PooledMediaPacket.Create(new byte[256], CodecType.H264,
            0, TimeSpan.Zero, true);
        journal.Append(packet);
        using var reader = dispatcher.Attach(new[] { 0 }, 16, 128);
        Assert.Equal(MediaPacketReadResult.Overrun, reader.TryRead(out _));
    }

    [Fact]
    public async Task CanAttachAfterLastReaderLeaves()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 128, 4096);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        for (var iteration = 0; iteration < 20; iteration++)
        {
            using var reader = dispatcher.Attach(new[] { 0 }, 128);
            using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                0, TimeSpan.FromMilliseconds(iteration), true);
            journal.Append(packet);
            await reader.WaitForDataAsync(timeout.Token);
            Assert.Equal(MediaPacketReadResult.Packet, reader.TryRead(out var received));
            received!.ReleaseReference();
        }
    }

    [Fact]
    public async Task ConcurrentAttachmentsPreserveReplayAndLiveSequence()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 1024, 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Publish(0);
        var producer = Task.Run(async () =>
        {
            for (var sequence = 1; sequence < 300; sequence++)
            {
                Publish(sequence);
                if (sequence % 10 == 0)
                    await Task.Delay(1, timeout.Token);
            }
        });
        var consumers = Enumerable.Range(0, 32).Select(_ => Task.Run(async () =>
        {
            using var reader = dispatcher.Attach(new[] { 0 }, 512);
            for (var expected = 0; expected < 300;)
            {
                await reader.WaitForDataAsync(timeout.Token);
                Assert.Equal(MediaPacketReadResult.Packet, reader.TryRead(out var packet));
                try
                {
                    Assert.Equal(expected++, packet!.SequenceNumber);
                }
                finally
                {
                    packet!.ReleaseReference();
                }
            }
        })).ToArray();
        await Task.WhenAll(consumers.Append(producer)).WaitAsync(timeout.Token);

        void Publish(int sequence)
        {
            using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                0, TimeSpan.FromMilliseconds(sequence), sequence == 0);
            packet.SequenceNumber = sequence;
            journal.Append(packet);
        }
    }

    [Fact]
    public async Task SelectedVideoWaitsForItsOwnKeyFrame()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true), (1, true) }, 128, 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0, 1 });
        using var reader = dispatcher.Attach(new[] { 1 }, 16);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Publish(0, 0, true);
        Publish(1, 1, false);
        Publish(2, 0, true);
        Publish(3, 1, true);
        Publish(4, 1, false);
        for (var expected = 3; expected <= 4; expected++)
        {
            await reader.WaitForDataAsync(timeout.Token);
            Assert.Equal(MediaPacketReadResult.Packet, reader.TryRead(out var packet));
            try
            {
                Assert.Equal(1, packet!.StreamIndex);
                Assert.Equal(expected, packet.SequenceNumber);
            }
            finally
            {
                packet!.ReleaseReference();
            }
        }

        Assert.Equal(MediaPacketReadResult.Empty, reader.TryRead(out _));

        void Publish(int sequence, int track, bool key)
        {
            using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                track, TimeSpan.FromMilliseconds(sequence), key);
            packet.SequenceNumber = sequence;
            journal.Append(packet);
        }
    }

    [Fact]
    public async Task SlowReaderOverrunDoesNotStopHealthyReader()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 128, 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var slow = dispatcher.Attach(new[] { 0 }, 2);
        using var healthy = dispatcher.Attach(new[] { 0 }, 8);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        for (var sequence = 0; sequence < 20; sequence++)
        {
            using var published = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                0, TimeSpan.FromMilliseconds(sequence), sequence == 0);
            published.SequenceNumber = sequence;
            journal.Append(published);
            await healthy.WaitForDataAsync(timeout.Token);
            Assert.Equal(MediaPacketReadResult.Packet, healthy.TryRead(out var received));
            try
            {
                Assert.Equal(sequence, received!.SequenceNumber);
            }
            finally
            {
                received!.ReleaseReference();
            }
        }

        Assert.Equal(MediaPacketReadResult.Overrun, slow.TryRead(out _));
    }

    [Fact]
    public async Task JournalTerminationWakesReaderAndRejectsNewAttachments()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 16, 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var reader = dispatcher.Attach(new[] { 0 }, 16);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var waiting = reader.WaitForDataAsync(timeout.Token).AsTask();
        journal.Dispose();
        await waiting;
        Assert.Equal(MediaPacketReadResult.Closed, reader.TryRead(out _));
        Assert.Throws<InvalidOperationException>(() => dispatcher.Attach(new[] { 0 }, 16));
    }

    [Fact]
    public async Task ReplayAndLiveHaveNoDuplicatesOrGaps()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 1024, 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        Publish(0);
        using var reader = dispatcher.Attach(new[] { 0 }, 1024);
        for (var i = 1; i < 500; i++)
        {
            Publish(i);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        for (var expected = 0; expected < 500;)
        {
            var result = reader.TryRead(out var packet);
            if (result == MediaPacketReadResult.Empty)
            {
                await reader.WaitForDataAsync(timeout.Token);
                continue;
            }

            Assert.Equal(MediaPacketReadResult.Packet, result);
            Assert.Equal(expected++, packet!.SequenceNumber);
            packet.ReleaseReference();
        }

        void Publish(int sequence)
        {
            using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                0, TimeSpan.FromMilliseconds(sequence), sequence == 0);
            packet.SequenceNumber = sequence;
            journal.Append(packet);
        }
    }

    [Fact]
    public void OversizedReplayReportsOverrunAndReleasesQueue()
    {
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 16, 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        for (var i = 0; i < 4; i++)
        {
            using var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264,
                0, TimeSpan.FromMilliseconds(i), i == 0);
            journal.Append(packet);
        }

        using var reader = dispatcher.Attach(new[] { 0 }, 2);
        Assert.Equal(MediaPacketReadResult.Overrun, reader.TryRead(out _));
    }

    [Fact]
    public async Task FanoutLatencyIsReportedOnlyWhenPacketReachedSubscribers()
    {
        var sink = new CapturingSink();
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 64, 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 }, metricsSink: sink, channel: "/live/cam");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Пакет без читателей: раздавать некому, латентность не мерится.
        using (var lonely = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264, 0, TimeSpan.Zero, true))
        {
            journal.Append(lonely);
        }

        using var reader = dispatcher.Attach(new[] { 0 }, 64);
        using (var delivered = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264, 0, TimeSpan.FromMilliseconds(40), true))
        {
            journal.Append(delivered);
        }

        while (sink.FanoutCount == 0)
            await Task.Delay(10, timeout.Token);

        var metric = sink.LastFanout;
        Assert.Equal("/live/cam", metric.Channel);
        Assert.Equal(0, metric.TrackIndex);
        Assert.Equal(1, metric.Subscribers);
        Assert.True(metric.DurationTicks > 0);
        Assert.Equal(MediaPacketReadResult.Packet, reader.TryRead(out var received));
        received!.ReleaseReference();
    }

    private sealed class CapturingSink : IMetricsSink
    {
        private readonly object _lock = new();
        private int _fanoutCount;
        private ChannelFanoutMetric _lastFanout;

        public int FanoutCount => Volatile.Read(ref _fanoutCount);

        public ChannelFanoutMetric LastFanout
        {
            get { lock (_lock) return _lastFanout; }
        }

        public void Record<T>(T evt) where T : struct, IMetricEvent
        {
            if (evt is not ChannelFanoutMetric fanout)
                return;

            lock (_lock)
            {
                _lastFanout = fanout;
                Interlocked.Increment(ref _fanoutCount);
            }
        }
    }
}
