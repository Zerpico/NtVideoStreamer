using System.Diagnostics;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Tests;

public class MediaJournalLoadTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(100, false)]
    [InlineData(500, false)]
    [InlineData(1000, false)]
    [InlineData(1, true)]
    [InlineData(10, true)]
    [InlineData(100, true)]
    [InlineData(500, true)]
    [InlineData(1000, true)]
    public async Task ConcurrentReaders(int readerCount, bool paced)
    {
        const int count = 6000;
        using var journal = new MediaPacketJournal(new[] { (0, true), (1, false) },
            count + 1, 64L * 1024 * 1024);
        using var video = PooledMediaPacket.Create(new byte[4096], CodecType.H264, 0, TimeSpan.Zero, true);
        using var audio = PooledMediaPacket.Create(new byte[256], CodecType.AAC, 1, TimeSpan.Zero);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readers = new Task[readerCount];
        var waits = new long[readerCount];
        for (var i = 0; i < readerCount; i++)
        {
            var index = i;
            var reader = journal.Attach(new[] { 0, 1 });
            readers[i] = Task.Run(async () =>
            {
                using (reader)
                {
                    await start.Task;
                    for (var received = 0; received < count;)
                    {
                        timeout.Token.ThrowIfCancellationRequested();
                        var result = reader.TryRead(out var packet);
                        if (result == MediaPacketReadResult.Empty)
                        {
                            waits[index]++;
                            await reader.WaitForDataAsync(timeout.Token);
                            continue;
                        }

                        if (result != MediaPacketReadResult.Packet ||
                            !ReferenceEquals(received % 2 == 0 ? video : audio, packet))
                        {
                            throw new InvalidOperationException("Unexpected packet or read result.");
                        }
                        packet!.ReleaseReference();
                        received++;
                    }
                }
            }, timeout.Token);
        }

        var durations = new long[count];
        var allocatedBefore = GC.GetTotalAllocatedBytes(true);
        var collections = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
        var watch = Stopwatch.StartNew();
        start.SetResult();
        await Task.Run(async () =>
        {
            for (var i = 0; i < count; i++)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var before = Stopwatch.GetTimestamp();
                journal.Append(i % 2 == 0 ? video : audio);
                durations[i] = Stopwatch.GetTimestamp() - before;
                if (paced && i % 10 == 9)
                    await Task.Delay(1, timeout.Token);
            }
        }, timeout.Token);
        await Task.WhenAll(readers);
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
        Array.Sort(durations);
        double Microseconds(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;
        output.WriteLine($"readers={readerCount} paced={paced} packets={count} elapsedMs={watch.Elapsed.TotalMilliseconds:F1} " +
            $"appendUs p50={Microseconds(durations[count / 2]):F2} p95={Microseconds(durations[(int)(count * .95)]):F2} " +
            $"p99={Microseconds(durations[(int)(count * .99)]):F2} max={Microseconds(durations[^1]):F2} " +
            $"allocatedBytes={allocated} waits={waits.Sum()} " +
            $"gc={GC.CollectionCount(0) - collections[0]}/{GC.CollectionCount(1) - collections[1]}/{GC.CollectionCount(2) - collections[2]}");
    }

    [Fact]
    public void SlowReaderAndConnectionChurnRemainBounded()
    {
        var baseline = PooledMediaPacket.AliveCount;
        using (var journal = new MediaPacketJournal(new[] { (0, true) }, 64, 64 * 1024))
        {
            using var slow = journal.Attach(new[] { 0 });
            for (var i = 0; i < 10000; i++)
            {
                using var packet = PooledMediaPacket.Create(new byte[1024], CodecType.H264,
                    0, TimeSpan.FromMilliseconds(i), i % 60 == 0);
                journal.Append(packet);
                using var newcomer = journal.Attach(new[] { 0 });
                var result = newcomer.TryRead(out var borrowed);
                if (result == MediaPacketReadResult.Packet)
                    borrowed!.ReleaseReference();

                Assert.True(PooledMediaPacket.AliveCount - baseline <= 65);
            }

            Assert.Equal(MediaPacketReadResult.Overrun, slow.TryRead(out _));
        }

        Assert.Equal(baseline, PooledMediaPacket.AliveCount);
        output.WriteLine("10000 allocated packets + attach/read/detach cycles; retained packets <= 64; slow reader Overrun; all references released.");
    }
}
