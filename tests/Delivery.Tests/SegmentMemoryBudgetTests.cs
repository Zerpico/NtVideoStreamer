using FluentAssertions;
using NtStreamer.Delivery.Common.Buffers;

namespace Delivery.Tests;

public sealed class SegmentMemoryBudgetTests
{
    [Fact]
    public void TryReserve_EnforcesLimitAndReleaseReturnsCapacity()
    {
        var budget = new SegmentMemoryBudget(100);

        budget.TryReserve(60).Should().BeTrue();
        budget.TryReserve(50).Should().BeFalse();
        budget.ReservedBytes.Should().Be(60);

        budget.Release(20);
        budget.TryReserve(50).Should().BeTrue();
        budget.ReservedBytes.Should().Be(90);

        budget.Release(500);
        budget.ReservedBytes.Should().Be(0);
    }
}
