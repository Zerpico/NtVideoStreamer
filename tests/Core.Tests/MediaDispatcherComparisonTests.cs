using System.Diagnostics;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Tests;

/// <summary>
/// Execution-model experiment using the production journal and packet ownership.
/// Group callbacks are deliberately synchronous; no network work is simulated.
/// </summary>
[Collection("Media load measurements")]
public class MediaDispatcherComparisonTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MonitoredFourChannels(bool dedicated)
    {
        await FourChannelsWithFiveHundredConsumersEach(4, dedicated);
        await using var monitor = new ProcessLoadMonitor();
        for (var round = 0; round < 5; round++)
        {
            await FourChannelsWithFiveHundredConsumersEach(4, dedicated);
        }

        output.WriteLine($"MODEL four-channels dedicated={dedicated} " + await monitor.FinishAsync());
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(8, false)]
    [InlineData(8, true)]
    public async Task FourChannelsWithFiveHundredConsumersEach(int groupsPerChannel, bool dedicated)
    {
        using var process = Process.GetCurrentProcess();
        var cpuStart = process.TotalProcessorTime;
        var allocatedStart = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var channels = new Task[4];
        for (var channel = 0; channel < channels.Length; channel++)
        {
            channels[channel] = CompareExecutionModels(500, groupsPerChannel, dedicated);
        }

        await Task.WhenAll(channels);
        watch.Stop();
        output.WriteLine($"TOTAL channels=4 consumers=2000 groupsPerChannel={groupsPerChannel} dedicated={dedicated} " +
            $"elapsedMs={watch.Elapsed.TotalMilliseconds:F1} " +
            $"cpuMs={(process.TotalProcessorTime - cpuStart).TotalMilliseconds:F1} " +
            $"allocatedBytes={GC.GetTotalAllocatedBytes(true) - allocatedStart}");
    }

    [Theory]
    [InlineData(100, 100, false)]
    [InlineData(100, 4, false)]
    [InlineData(100, 4, true)]
    [InlineData(1000, 1000, false)]
    [InlineData(1000, 4, false)]
    [InlineData(1000, 4, true)]
    public async Task CompareExecutionModels(int consumers, int groups, bool dedicated)
    {
        const int count = 3000;
        using var journal = new MediaPacketJournal(new[] { (0, true), (1, false) },
            count + 1, 32L * 1024 * 1024);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var start = new ManualResetEventSlim();
        var packets = new PooledMediaPacket[count];
        var published = new long[count];
        var received = new int[consumers];
        var latency = new long[groups][];
        var tasks = new Task[groups];
        var threads = new List<Thread>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                var video = i % 2 == 0;
                packets[i] = PooledMediaPacket.Create(new byte[video ? 1024 : 128],
                    video ? CodecType.H264 : CodecType.AAC, video ? 0 : 1,
                    TimeSpan.FromMilliseconds(i * 10), video && i % 120 == 0);
                packets[i].SequenceNumber = i;
            }

            for (var g = 0; g < groups; g++)
            {
                var group = g;
                var reader = journal.Attach(new[] { 0, 1 });
                latency[group] = new long[count];
                if (dedicated)
                {
                    var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    tasks[g] = completion.Task;
                    var thread = new Thread(() =>
                    {
                        try
                        {
                            RunAsync(reader, group, true).GetAwaiter().GetResult();
                            completion.SetResult();
                        }
                        catch (Exception ex)
                        {
                            completion.SetException(ex);
                        }
                    })
                    { IsBackground = true, Name = $"media-experiment-{g}" };
                    threads.Add(thread);
                    thread.Start();
                }
                else
                {
                    tasks[g] = Task.Run(() => RunAsync(reader, group, false));
                }
            }

            var allocationStart = GC.GetTotalAllocatedBytes(true);
            var cpuStart = Process.GetCurrentProcess().TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            var append = new long[count];
            start.Set();
            for (var i = 0; i < count; i++)
            {
                published[i] = Stopwatch.GetTimestamp();
                journal.Append(packets[i]);
                append[i] = Stopwatch.GetTimestamp() - published[i];
                if (i % 30 == 29)
                    await Task.Delay(1, timeout.Token);
            }

            await Task.WhenAll(tasks).WaitAsync(timeout.Token);
            watch.Stop();
            var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpuStart;
            var allocated = GC.GetTotalAllocatedBytes(true) - allocationStart;
            Assert.All(received, value => Assert.Equal(count, value));
            var deliveries = latency.SelectMany(values => values).ToArray();
            Array.Sort(deliveries);
            Array.Sort(append);
            double Us(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;
            output.WriteLine($"consumers={consumers} groups={groups} dedicated={dedicated} " +
                $"elapsedMs={watch.Elapsed.TotalMilliseconds:F1} cpuMs={cpu.TotalMilliseconds:F1} allocated={allocated} " +
                $"appendP99Us={Us(append[(int)(count * .99)]):F2} " +
                $"deliveryP99Us={Us(deliveries[(int)(deliveries.Length * .99)]):F2}");
        }
        finally
        {
            timeout.Cancel();
            start.Set();
            try
            {
                await Task.WhenAll(tasks.Where(task => task is not null)).WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (OperationCanceledException)
            {
            }

            foreach (var thread in threads)
            {
                thread.Join(TimeSpan.FromSeconds(5));
            }

            foreach (var packet in packets)
            {
                packet?.ReleaseReference();
            }
        }

        async Task RunAsync(IMediaPacketReader reader, int group, bool blocking)
        {
            using (reader)
            {
                start.Wait(timeout.Token);
                for (var sequence = 0; sequence < count;)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    var result = reader.TryRead(out var packet);
                    if (result == MediaPacketReadResult.Empty)
                    {
                        var wait = reader.WaitForDataAsync(timeout.Token);
                        if (blocking)
                            wait.AsTask().GetAwaiter().GetResult();
                        else
                            await wait.ConfigureAwait(false);

                        continue;
                    }

                    if (result != MediaPacketReadResult.Packet)
                        throw new InvalidOperationException($"Unexpected result {result}.");

                    try
                    {
                        if (packet!.SequenceNumber != sequence)
                            throw new InvalidOperationException("Publication order violation.");

                        for (var client = group; client < consumers; client += groups)
                        {
                            if (received[client] != sequence)
                                throw new InvalidOperationException("Consumer order violation.");

                            // Model a callback borrowing the packet for this invocation.
                            packet.AddReference();
                            received[client]++;
                            packet.ReleaseReference();
                        }

                        latency[group][sequence] = Stopwatch.GetTimestamp() - published[sequence];
                        sequence++;
                    }
                    finally
                    {
                        packet!.ReleaseReference();
                    }
                }
            }
        }
    }
}
