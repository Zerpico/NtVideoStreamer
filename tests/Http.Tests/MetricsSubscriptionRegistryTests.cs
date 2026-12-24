using FluentAssertions;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Http.Realtime;
using NtStreamer.Http.Services.Metrics;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Tests;

public class MetricsSubscriptionRegistryTests
{
    [Fact]
    public void MatchingSubscriptions_ShareOneGroupAndSchedule()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey key = Key("cam", TimeSpan.FromSeconds(2));

        MetricsSubscriptionRegistry.Registration first = registry.Register("one", Guid.NewGuid(), key);
        MetricsSubscriptionRegistry.Registration second = registry.Register("two", Guid.NewGuid(), key);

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
        MetricsSubscriptionKey key = Key(null, TimeSpan.FromSeconds(2));
        Guid firstId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();

        registry.Register("one", firstId, key).AddConnectionToGroup.Should().BeTrue();
        registry.Register("one", secondId, key).AddConnectionToGroup.Should().BeFalse();

        registry.Remove("one", firstId).RemoveConnectionFromGroup.Should().BeFalse();
        registry.Remove("one", secondId).RemoveConnectionFromGroup.Should().BeTrue();

        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
    }

    [Fact]
    public void DifferentIntervals_UseDifferentGroups()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey fast = Key(null, TimeSpan.FromSeconds(1));
        MetricsSubscriptionKey slow = Key(null, TimeSpan.FromSeconds(5));

        registry.Register("one", Guid.NewGuid(), fast);
        registry.Register("two", Guid.NewGuid(), slow);

        fast.GroupName.Should().NotBe(slow.GroupName);
        registry.TakeDue(DateTimeOffset.UtcNow.AddSeconds(6)).Should().HaveCount(2);
    }

    [Fact]
    public void SubscriptionLimit_IsAppliedPerConnection()
    {
        MetricsSubscriptionRegistry registry = new ChannelMetricsSubscriptionRegistry(Options.Create(new RealtimeConfig
        {
            MetricsDefaultInterval = TimeSpan.FromSeconds(2),
            MaxMetricsSubscriptionsPerConnection = 1
        }));

        registry.Register("one", Guid.NewGuid(), Key(null, TimeSpan.FromSeconds(2)));

        Action subscribe = () => registry.Register(
            "one", Guid.NewGuid(), Key("cam", TimeSpan.FromSeconds(2)));

        subscribe.Should().Throw<MetricsSubscriptionLimitException>();
    }

    [Fact]
    public void Disconnect_RemovesConnectionFromEveryGroup()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey detail = Key("cam", TimeSpan.FromSeconds(2));
        MetricsSubscriptionKey summary = Key(null, TimeSpan.FromSeconds(2));
        registry.Register("one", Guid.NewGuid(), detail);
        registry.Register("one", Guid.NewGuid(), summary);

        registry.RemoveConnection("one");
        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
    }

    [Fact]
    public void RemoveGroup_RemovesEveryConnectionSubscriptionForThatKey()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        MetricsSubscriptionKey key = Key("cam", TimeSpan.FromSeconds(2));
        registry.Register("one", Guid.NewGuid(), key);
        registry.Register("two", Guid.NewGuid(), key);

        registry.RemoveGroup(key).Should().BeEquivalentTo("one", "two");
        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
    }

    [Fact]
    public void Clear_StopsSchedulingAfterPublisherShutdown()
    {
        MetricsSubscriptionRegistry registry = CreateRegistry();
        registry.Register("one", Guid.NewGuid(), Key("cam", TimeSpan.FromSeconds(2)));

        registry.Clear();

        registry.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
        registry.GetDelayUntilNextSend(DateTimeOffset.UtcNow).Should().BeNull();
    }

    [Fact]
    public void SystemAndChannelRegistries_AreIndependentForSameConnectionId()
    {
        var options = Options.Create(new RealtimeConfig());
        var system = new SystemMetricsSubscriptionRegistry(options);
        var channels = new ChannelMetricsSubscriptionRegistry(options);
        MetricsSubscriptionKey key = Key(null, TimeSpan.FromSeconds(2));

        system.Register("same-connection-id", Guid.NewGuid(), key);
        channels.Register("same-connection-id", Guid.NewGuid(), key);
        system.RemoveConnection("same-connection-id");

        system.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().BeEmpty();
        channels.TakeDue(DateTimeOffset.UtcNow.AddMinutes(1)).Should().ContainSingle();
    }

    private static MetricsSubscriptionRegistry CreateRegistry() =>
        new ChannelMetricsSubscriptionRegistry(Options.Create(new RealtimeConfig()));

    private static MetricsSubscriptionKey Key(string? channel, TimeSpan interval, bool includeSubscribers = false) =>
        new(channel, interval, includeSubscribers);
}
