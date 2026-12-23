using FluentAssertions;
using NtStreamer.Http.Realtime;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Tests;

public class MetricsSubscriptionPolicyTests
{
    [Fact]
    public void MissingInterval_UsesConfiguredDefault()
    {
        MetricsSubscriptionPolicy.ResolveInterval(null, TimeSpan.FromSeconds(2))
            .Should().Be(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void LegacyOneSecondDefault_IsRaisedToMinimum()
    {
        MetricsSubscriptionPolicy.ResolveInterval(null, TimeSpan.FromSeconds(1))
            .Should().Be(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(60)]
    public void Interval_AllowsInclusiveBounds(int seconds)
    {
        MetricsSubscriptionPolicy.ResolveInterval(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(2))
            .Should().Be(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(61)]
    public void Interval_RejectsValuesOutsideBounds(int seconds)
    {
        Action resolve = () => MetricsSubscriptionPolicy.ResolveInterval(
            TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(2));

        resolve.Should().Throw<ArgumentOutOfRangeException>();
    }
}
