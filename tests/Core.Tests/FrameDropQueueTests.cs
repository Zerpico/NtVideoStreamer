using NtStreamer.Core;

namespace NtStreamer.Core.Tests;

public class FrameDropQueueTests
{
    private sealed class Frame(int id, bool key)
    {
        public int Id { get; } = id;
        public bool Key { get; } = key;
        public bool Released { get; set; }
    }

    private static FrameDropQueue<Frame> Create(int max, int min) =>
        new(max, min, f => f.Key, f => f.Released = true);

    private static List<int> Drain(FrameDropQueue<Frame> queue)
    {
        var ids = new List<int>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        while (queue.TryDequeue(out var frame, cts.Token))
            ids.Add(frame.Id);
        return ids;
    }

    [Fact]
    public void AllKeyFrames_OverflowKeepsMinNewest()
    {
        var queue = Create(max: 5, min: 2);
        var frames = Enumerable.Range(0, 6).Select(i => new Frame(i, key: true)).ToArray();

        foreach (var frame in frames)
            queue.Enqueue(frame);

        Assert.Equal([4, 5], Drain(queue));
        Assert.Equal(4, queue.Dropped);
        Assert.All(frames.Take(4), f => Assert.True(f.Released));
    }

    [Fact]
    public void BelowMax_NothingDropped()
    {
        var queue = Create(max: 5, min: 1);
        for (var i = 0; i < 5; i++)
            queue.Enqueue(new Frame(i, key: true));

        Assert.Equal([0, 1, 2, 3, 4], Drain(queue));
        Assert.Equal(0, queue.Dropped);
    }

    [Fact]
    public void Gop_OverflowDropsWholeOldGops()
    {
        // GOP по 3 кадра: K P P K P P K P ...
        var queue = Create(max: 7, min: 1);
        for (var i = 0; i < 8; i++)
            queue.Enqueue(new Frame(i, key: i % 3 == 0));

        Assert.Equal([6, 7], Drain(queue));
        Assert.Equal(6, queue.Dropped);
    }

    [Fact]
    public void Gop_KeepsMinWhenLastFrameIsKey()
    {
        var queue = Create(max: 6, min: 1);
        for (var i = 0; i < 7; i++)
            queue.Enqueue(new Frame(i, key: i % 3 == 0));

        Assert.Equal([6], Drain(queue));
    }

    [Fact]
    public void SingleGopLongerThanMax_ClearsAndWaitsForNextKey()
    {
        var queue = Create(max: 4, min: 1);
        var frames = Enumerable.Range(0, 7).Select(i => new Frame(i, key: i is 0 or 6)).ToArray();

        foreach (var frame in frames)
            queue.Enqueue(frame);

        // 0..4 сброшены при переполнении, 5 - неключевой до следующего ключевого.
        Assert.Equal([6], Drain(queue));
        Assert.Equal(6, queue.Dropped);
        Assert.All(frames.Take(6), f => Assert.True(f.Released));
    }

    [Fact]
    public void NonKeyFramesBeforeFirstKey_AreDropped()
    {
        var queue = Create(max: 10, min: 1);
        queue.Enqueue(new Frame(0, key: false));
        queue.Enqueue(new Frame(1, key: false));
        queue.Enqueue(new Frame(2, key: true));
        queue.Enqueue(new Frame(3, key: false));

        Assert.Equal([2, 3], Drain(queue));
        Assert.Equal(2, queue.Dropped);
    }

    [Fact]
    public void OverflowAfterConsumerTookKey_CutsAtNextKey()
    {
        var queue = Create(max: 4, min: 1);
        queue.Enqueue(new Frame(0, key: true));
        Assert.True(queue.TryDequeue(out _, CancellationToken.None));

        // Хвост GOP 1..2 без ключевого в начале, затем новый GOP.
        for (var i = 1; i < 6; i++)
            queue.Enqueue(new Frame(i, key: i == 3));

        Assert.Equal([3, 4, 5], Drain(queue));
    }

    [Fact]
    public void Clear_ReleasesAllAndRequiresKey()
    {
        var queue = Create(max: 10, min: 1);
        var frames = new[] { new Frame(0, true), new Frame(1, false) };
        foreach (var frame in frames)
            queue.Enqueue(frame);

        queue.Clear();
        queue.Enqueue(new Frame(2, key: false));
        queue.Enqueue(new Frame(3, key: true));

        Assert.All(frames, f => Assert.True(f.Released));
        Assert.Equal([3], Drain(queue));
        Assert.Equal(3, queue.Dropped);
    }

    [Fact]
    public async Task TryDequeue_WaitsForItem()
    {
        var queue = Create(max: 10, min: 1);
        var reader = Task.Run(() => queue.TryDequeue(out var frame, CancellationToken.None) ? frame.Id : -1);

        await Task.Delay(50);
        Assert.False(reader.IsCompleted);
        queue.Enqueue(new Frame(42, key: true));

        Assert.Equal(42, await reader.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task TryDequeue_ReturnsFalseOnCancel()
    {
        var queue = Create(max: 10, min: 1);
        using var cts = new CancellationTokenSource();
        var reader = Task.Run(() => queue.TryDequeue(out _, cts.Token));

        await Task.Delay(50);
        cts.Cancel();

        Assert.False(await reader.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void InvalidThresholds_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(max: 0, min: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(max: 2, min: 3));
    }
}
