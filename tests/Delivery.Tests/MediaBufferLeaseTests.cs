using FluentAssertions;
using NtStreamer.Core.Buffers;

namespace Delivery.Tests;

public sealed class MediaBufferLeaseTests
{
    [Fact]
    public void RetainAndRelease_DisposeOwnerAndRunCallbackOnceAtFinalRelease()
    {
        var owner = new TrackingOwner();
        var callbackCount = 0;
        var lease = MediaBufferLease.Create(new byte[] { 1, 2, 3 }, owner, () => callbackCount++);

        lease.TryAddRef().Should().BeTrue();
        lease.Release();

        owner.Disposed.Should().BeFalse();
        callbackCount.Should().Be(0);
        lease.Data.ToArray().Should().Equal(1, 2, 3);

        lease.Release();

        owner.Disposed.Should().BeTrue();
        callbackCount.Should().Be(1);
        lease.TryAddRef().Should().BeFalse();
        var act = () => _ = lease.Data;
        act.Should().Throw<ObjectDisposedException>();
    }

    private sealed class TrackingOwner : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }
}
