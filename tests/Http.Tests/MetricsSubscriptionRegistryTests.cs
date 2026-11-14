using FluentAssertions;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Realtime;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Tests;

public class MetricsSubscriptionRegistryTests
{
    [Fact]
    public void MatchingSubscriptions_ShareOneGroupAndSchedule()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey key = Key(MetricsTopic.ChannelDetail, "cam", TimeSpan.FromSeconds(2));

        MetricsSubscriptionRegistry.Registration first = registry.Register("one", Request(), key);
        MetricsSubscriptionRegistry.Registration second = registry.Register("two", Request(), key);

        first.AddConnectionToGroup.Should().BeTrue();
        second.AddConnectionToGroup.Should().BeTrue();
        first.Key.GroupName.Should().Be(second.Key.GroupName);

        IReadOnlyList<MetricsSubscriptionKey> due = registry.TakeDue(DateTimeOffset.UtcNow.AddSeconds(3));
        due.Should().ContainSingle().Which.Should().Be(key);
    }

    [Fact]
    public void MultipleSubscriptionsOnOneConnection_OnlyRemoveGroupAfterLastUnsubscribe()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey key = Key(MetricsTopic.System, null, TimeSpan.FromSeconds(2));
        MetricsSubscriptionRequest firstRequest = Request();
        MetricsSubscriptionRequest secondRequest = Request();

        registry.Register("one", firstRequest, key).AddConnectionToGroup.Should().BeTrue();
        registry.Register("one", secondRequest, key).AddConnectionToGroup.Should().BeFalse();

        registry.Remove("one", firstRequest.SubscriptionId).RemoveConnectionFromGroup.Should().BeFalse();
        registry.Remove("one", secondRequest.SubscriptionId).RemoveConnectionFromGroup.Should().BeTrue();

        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
    }

    [Fact]
    public void DifferentIntervals_UseDifferentGroups()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey fast = Key(MetricsTopic.ChannelsSummary, null, TimeSpan.FromSeconds(1));
        MetricsSubscriptionKey slow = Key(MetricsTopic.ChannelsSummary, null, TimeSpan.FromSeconds(5));

        registry.Register("one", Request(), fast);
        registry.Register("two", Request(), slow);

        fast.GroupName.Should().NotBe(slow.GroupName);
        registry.TakeDue(DateTimeOffset.UtcNow.AddSeconds(6)).Should().HaveCount(2);
    }

    [Fact]
    public void SubscriptionLimit_IsAppliedPerConnection()
    {
        MetricsSubscriptionRegistry registry = new(Options.Create(new RealtimeConfig
        {
            MetricsDefaultInterval = TimeSpan.FromSeconds(2),
            MaxMetricsSubscriptionsPerConnection = 1
        }));

        registry.Register("one", Request(), Key(MetricsTopic.System, null, TimeSpan.FromSeconds(2)));

        Action subscribe = () => registry.Register(
            "one", Request(), Key(MetricsTopic.ChannelsSummary, null, TimeSpan.FromSeconds(2)));

        subscribe.Should().Throw<MetricsSubscriptionLimitException>();
    }

    [Fact]
    public void Disconnect_RemovesConnectionFromEveryGroup()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey detail = Key(MetricsTopic.ChannelDetail, "cam", TimeSpan.FromSeconds(2));
        MetricsSubscriptionKey system = Key(MetricsTopic.System, null, TimeSpan.FromSeconds(2));
        registry.Register("one", Request(), detail);
        registry.Register("one", Request(), system);

        registry.RemoveConnection("one");
        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
    }

    [Fact]
    public void RemoveGroup_RemovesEveryConnectionSubscriptionForThatKey()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey key = Key(MetricsTopic.ChannelDetail, "cam", TimeSpan.FromSeconds(2));
        registry.Register("one", Request(), key);
        registry.Register("two", Request(), key);

        registry.RemoveGroup(key).Should().BeEquivalentTo("one", "two");
        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
    }

    private static MetricsSubscriptionRegistry CreateRegistry() =>
        new(Options.Create(new RealtimeConfig()));

    private static MetricsSubscriptionRequest Request() => new()
    {
        SubscriptionId = Guid.NewGuid()
    };

    private static MetricsSubscriptionKey Key(MetricsTopic topic, string? channel, TimeSpan interval) =>
        new(topic, channel, interval, IncludeSubscribers: false);
}
