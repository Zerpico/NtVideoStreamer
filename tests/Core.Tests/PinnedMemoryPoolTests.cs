using NtStreamer.Core;

namespace NtStreamer.Core.Tests;

public class PinnedMemoryPoolTests
{
    [Fact]
    public void DisposedOwnerCannotReturnAnotherLease()
    {
        var pool = PinnedMemoryPool<byte>.Shared;
        var first = pool.Rent(1024);
        first.Dispose();
        using var second = pool.Rent(1024);
        Assert.NotSame(first, second);
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.Pointer);
        using var third = pool.Rent(1024);
        Assert.NotEqual(second.Pointer, third.Pointer);
    }

    [Theory]
    [InlineData(1, 64)]
    [InlineData(65, 128)]
    [InlineData(1025, 2048)]
    public void RentRoundsUp(int requested, int expected)
    {
        using var owner = PinnedMemoryPool<byte>.Shared.Rent(requested);
        Assert.Equal(expected, owner.Length);
        owner.Span[0] = 42;
        Assert.Equal(42, owner.Memory.Span[0]);
    }
}
