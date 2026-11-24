using System.Diagnostics;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Tests;

[Collection("Media load measurements")]
public class ProductionDispatcherLoadTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(600)]
    public async Task AllocationByPublicationBatch(int batchSize)
    {
        const int count = 600;
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 1024, 16 * 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var initial = GC.GetTotalAllocatedBytes(true);
        var readers = Enumerable.Range(0, 500).Select(_ => dispatcher.Attach(new[] { 0 }, 1024)).ToArray();
        var setupBytes = GC.GetTotalAllocatedBytes(true) - initial;
        long waits = 0;
        var tasks = readers.Select(reader => Task.Run(async () =>
        {
            using (reader)
            {
                for (var expected = 0; expected < count;)
                {
                    var result = reader.TryRead(out var packet);
                    if (result == MediaPacketReadResult.Empty)
                    {
                        Interlocked.Increment(ref waits);
                        await reader.WaitForDataAsync(timeout.Token);
                        continue;
                    }

                    if (result != MediaPacketReadResult.Packet)
                        throw new InvalidOperationException($"Unexpected {result}.");
                    try
                    {
                        if (packet!.SequenceNumber != expected++)
                            throw new InvalidOperationException("Sequence mismatch.");
                    }
                    finally
                    {
                        packet!.ReleaseReference();
                    }
                }
            }
        })).ToArray();
        var deliveryStart = GC.GetTotalAllocatedBytes(true);
        for (var sequence = 0; sequence < count; sequence++)
        {
            using var packet = PooledMediaPacket.Create(new byte[1024], CodecType.H264,
                0, TimeSpan.FromMilliseconds(sequence), sequence == 0);
            packet.SequenceNumber = sequence;
            journal.Append(packet);
            if ((sequence + 1) % batchSize == 0)
                await Task.Delay(1, timeout.Token);
        }

        await Task.WhenAll(tasks).WaitAsync(timeout.Token);
        output.WriteLine($"batch={batchSize} setupBytes={setupBytes} deliveryBytes={GC.GetTotalAllocatedBytes(true) - deliveryStart} waits={waits}");
    }

    [Fact]
    public async Task RepeatedFourChannelLoad()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RunChannel()));
        await using var monitor = new ProcessLoadMonitor();
        var allocated = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        for (var round = 0; round < 10; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RunChannel()));
        }

        output.WriteLine($"Production repeated: rounds=10 deliveries=12000000 elapsedMs={watch.ElapsedMilliseconds} " +
            $"allocatedBytes={GC.GetTotalAllocatedBytes(true) - allocated}");
        output.WriteLine(await monitor.FinishAsync());
    }

    [Fact]
    public async Task FourChannelsWithFiveHundredReaders()
    {
        await using var monitor = new ProcessLoadMonitor();
        var watch = Stopwatch.StartNew();
        var channels = Enumerable.Range(0, 4).Select(_ => RunChannel()).ToArray();
        await Task.WhenAll(channels);
        output.WriteLine($"Production dispatchers: 4 channels x 500 readers, 600 packets/channel, elapsedMs={watch.ElapsedMilliseconds}");
        output.WriteLine(await monitor.FinishAsync());
    }

    private static async Task RunChannel()
    {
        const int count = 600;
        using var journal = new MediaPacketJournal(new[] { (0, true) }, 1024, 16 * 1024 * 1024);
        using var dispatcher = new MediaPacketDispatcher(journal, new[] { 0 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var readers = Enumerable.Range(0, 500).Select(_ => dispatcher.Attach(new[] { 0 }, 1024)).ToArray();
        var tasks = readers.Select(reader => Task.Run(async () =>
        {
            using (reader)
            {
                for (var expected = 0; expected < count;)
                {
                    var result = reader.TryRead(out var packet);
                    if (result == MediaPacketReadResult.Empty)
                    {
                        await reader.WaitForDataAsync(timeout.Token);
                        continue;
                    }

                    if (result != MediaPacketReadResult.Packet)
                        throw new InvalidOperationException($"Unexpected {result}.");

                    try
                    {
                        if (packet!.SequenceNumber != expected++)
                            throw new InvalidOperationException("Sequence mismatch.");
                    }
                    finally
                    {
                        packet!.ReleaseReference();
                    }
                }
            }
        })).ToArray();

        for (var i = 0; i < count; i++)
        {
            using var packet = PooledMediaPacket.Create(new byte[1024], CodecType.H264,
                0, TimeSpan.FromMilliseconds(i), i % 60 == 0);
            packet.SequenceNumber = i;
            journal.Append(packet);
            if (i % 10 == 9)
                await Task.Delay(1, timeout.Token);
        }

        await Task.WhenAll(tasks).WaitAsync(timeout.Token);
    }
}
