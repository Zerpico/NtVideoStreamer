using System.Diagnostics;
using System.Threading.Channels;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Tests;

[Collection("Media load measurements")]
public class MediaAsyncConsumerLoadTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MonitoredAsyncConsumers(bool dedicated)
    {
        // Warm up before process sampling; each measured round includes setup and teardown.
        await BoundedAsyncConsumers(dedicated);
        await using var monitor = new ProcessLoadMonitor();
        for (var round = 0; round < 5; round++)
        {
            await BoundedAsyncConsumers(dedicated);
        }

        output.WriteLine($"MODEL async-consumers dedicated={dedicated} " + await monitor.FinishAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoundedAsyncConsumers(bool dedicated)
    {
        const int consumers = 500;
        const int count = 600;
        // Очередь в 256 пакетов даёт запас на планировщик медленных CI-раннеров,
        // при этом медленный клиент 0 (10 мс на пакет) всё равно переполняет её и отключается.
        const int queueCapacity = 256;
        using var journal = new MediaPacketJournal(new[] { (0, true) }, count + 1, 16 * 1024 * 1024);
        using var reader = journal.Attach(new[] { 0 });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var queues = new Channel<PooledMediaPacket>[consumers];
        var dropped = new bool[consumers];
        var received = new int[consumers];
        var published = new long[count];
        var latencies = new long[consumers][];
        var tasks = new Task[consumers];
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingConsumers = consumers;
        for (var i = 0; i < consumers; i++)
        {
            var client = i;
            queues[i] = Channel.CreateBounded<PooledMediaPacket>(new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false
            });
            latencies[i] = new long[count];
            tasks[i] = Task.Run(async () =>
            {
                // Не даём диспетчеру начать рассылку, пока все читатели не созданы и не встали в ожидание.
                if (Interlocked.Decrement(ref pendingConsumers) == 0)
                    ready.TrySetResult();
                await ready.Task.ConfigureAwait(false);

                await foreach (var packet in queues[client].Reader.ReadAllAsync(timeout.Token))
                {
                    try
                    {
                        // После отключения клиента очередь не вычитываем с задержкой —
                        // просто освобождаем оставшиеся пакеты.
                        if (Volatile.Read(ref dropped[client]))
                            continue;

                        if (packet.SequenceNumber != received[client])
                            throw new InvalidOperationException("Consumer sequence mismatch.");

                        latencies[client][received[client]++] = Stopwatch.GetTimestamp() - published[packet.SequenceNumber];
                        if (client == 0)
                            await Task.Delay(10, timeout.Token);
                    }
                    finally
                    {
                        packet.ReleaseReference();
                    }
                }
            });
        }

        await ready.Task.WaitAsync(timeout.Token);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread? thread = null;
        Task dispatcher;
        if (dedicated)
        {
            thread = new Thread(() =>
            {
                try
                {
                    Dispatch(true).GetAwaiter().GetResult();
                    completion.SetResult();
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            })
            { IsBackground = true };
            thread.Start();
            dispatcher = completion.Task;
        }
        else
        {
            dispatcher = Task.Run(() => Dispatch(false));
        }

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
        {
            using var packet = PooledMediaPacket.Create(new byte[1024], CodecType.H264,
                0, TimeSpan.FromMilliseconds(i), i % 60 == 0);
            packet.SequenceNumber = i;
            published[i] = Stopwatch.GetTimestamp();
            journal.Append(packet);
            // Фиксированные ~10 мс на пачку из 10 пакетов: Task.Delay(1) на Linux
            // возвращается за ~1 мс и даёт в 10 раз больший поток, чем на Windows,
            // из-за чего очереди здоровых читателей переполняются на медленном CI.
            if (i % 10 == 9)
                await Task.Delay(10, timeout.Token);
        }

        await dispatcher.WaitAsync(timeout.Token);
        await Task.WhenAll(tasks).WaitAsync(timeout.Token);
        thread?.Join();
        watch.Stop();
        var allocationDelta = GC.GetTotalAllocatedBytes(true) - allocated;
        var cpuDelta = process.TotalProcessorTime - cpu;
        var samples = new List<long>();
        for (var i = 1; i < consumers; i++)
        {
            if (!dropped[i])
            {
                Assert.Equal(count, received[i]);
                samples.AddRange(latencies[i]);
            }
        }

        samples.Sort();
        Assert.True(dropped[0]);
        Assert.NotEmpty(samples);
        output.WriteLine($"dedicated={dedicated} consumers={consumers} elapsedMs={watch.Elapsed.TotalMilliseconds:F1} " +
            $"cpuMs={cpuDelta.TotalMilliseconds:F1} allocated={allocationDelta} disconnected={dropped.Count(value => value)} " +
            $"healthyDeliveryP99Us={samples[(int)(samples.Count * .99)] * 1_000_000.0 / Stopwatch.Frequency:F2}");

        async Task Dispatch(bool blocking)
        {
            try
            {
                for (var sequence = 0; sequence < count;)
                {
                    var result = reader.TryRead(out var packet);
                    if (result == MediaPacketReadResult.Empty)
                    {
                        var wait = reader.WaitForDataAsync(timeout.Token);
                        if (blocking)
                            wait.AsTask().GetAwaiter().GetResult();
                        else
                            await wait;

                        continue;
                    }

                    if (result != MediaPacketReadResult.Packet)
                        throw new InvalidOperationException($"Unexpected result {result}.");

                    try
                    {
                        for (var client = 0; client < consumers; client++)
                        {
                            if (dropped[client])
                                continue;

                            packet!.AddReference();
                            if (!queues[client].Writer.TryWrite(packet))
                            {
                                packet.ReleaseReference();
                                dropped[client] = true;
                                queues[client].Writer.TryComplete();
                            }
                        }
                    }
                    finally
                    {
                        packet!.ReleaseReference();
                    }

                    sequence++;
                }
            }
            finally
            {
                foreach (var queue in queues)
                {
                    queue.Writer.TryComplete();
                }
            }
        }
    }
}
