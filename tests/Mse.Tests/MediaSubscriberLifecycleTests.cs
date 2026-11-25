using Mse.Tests.TestDoubles;
using NtStreamer.Application;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using Xunit;

namespace Mse.Tests;

public class MediaSubscriberLifecycleTests
{
    [Fact]
    public async Task ProcessingFailureReleasesPacketAndCompletesCleanup()
    {
        using var reader = new TestPacketReader();
        var packet = PooledMediaPacket.Create(new byte[] { 1 }, CodecType.H264, 0, TimeSpan.Zero, true);
        reader.Add(packet);
        using var subscriber = new Subscriber { FailProcessing = true, FailClosing = true };
        subscriber.StartReading(reader);

        await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(packet.IsDisposed);
        Assert.Equal(1, subscriber.CloseCount);
    }

    [Fact]
    public async Task ConcurrentStartAndDisposeCloseExactlyOnce()
    {
        for (var i = 0; i < 100; i++)
        {
            using var reader = new TestPacketReader();
            var subscriber = new Subscriber();
            var start = Task.Run(() =>
            {
                try
                {
                    subscriber.StartReading(reader);
                }
                catch (ObjectDisposedException)
                {
                }
            });
            var dispose = Task.Run(subscriber.Dispose);

            await Task.WhenAll(start, dispose);
            await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, subscriber.CloseCount);
        }
    }

    [Fact]
    public async Task DisposeBeforeStartClosesExactlyOnce()
    {
        var subscriber = new Subscriber();
        subscriber.Dispose();
        subscriber.Dispose();

        await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, subscriber.CloseCount);
        using var reader = new TestPacketReader();
        Assert.Throws<ObjectDisposedException>(() => subscriber.StartReading(reader));
    }

    [Fact]
    public async Task DisposeCancelsIdleReaderAndClosesExactlyOnce()
    {
        var subscriber = new Subscriber();
        using var reader = new TestPacketReader();
        subscriber.StartReading(reader);
        subscriber.Dispose();

        await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, subscriber.CloseCount);
    }

    [Fact]
    public async Task OverrunClosesWithoutProcessingDependentPackets()
    {
        using var subscriber = new Subscriber();
        subscriber.StartReading(new OverrunReader());

        await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, subscriber.CloseCount);
        Assert.Equal(0, subscriber.SentPackets);
    }

    [Fact]
    public async Task LostPacketsAreReportedAfterOverrun()
    {
        using var subscriber = new Subscriber();
        subscriber.StartReading(new OverrunReader());

        await subscriber.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(7, subscriber.DroppedPackets);
    }

    private sealed class OverrunReader : IMediaPacketReader
    {
        public long DroppedPackets => 7;

        public void Dispose() { }
        public MediaPacketReadResult TryRead(out PooledMediaPacket? packet)
        {
            packet = null;
            return MediaPacketReadResult.Overrun;
        }

        public ValueTask WaitForDataAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Overrun must terminate reading.");
    }

    private sealed class Subscriber : MediaSubscriberBase
    {
        public int CloseCount;
        public bool FailProcessing;
        public bool FailClosing;

        public Subscriber() : base(new FakeMediaChannel("test"), "subscriber", new[] { 0 }) { }

        protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
        {
            if (FailProcessing)
                throw new InvalidOperationException("Processing failure.");

            return ValueTask.CompletedTask;
        }

        protected override void OnClosed()
        {
            Interlocked.Increment(ref CloseCount);
            if (FailClosing)
                throw new InvalidOperationException("Closing failure.");
        }
    }
}
