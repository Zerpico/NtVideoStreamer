using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NtStreamer.SDK.Realtime;

namespace FrontendShared.Tests;

public class RealtimeRetryPolicyTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 10)]
    [InlineData(4, 30)]
    [InlineData(10, 30)]
    public void NextRetryDelay_GrowsUpToLimit(long retries, int expectedSeconds)
    {
        var policy = new RealtimeRetryPolicy();

        TimeSpan? delay = policy.NextRetryDelay(new RetryContext { PreviousRetryCount = retries });

        delay.Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }
}
