using FluentAssertions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Core.Tests;

public class ServerConfigNormalizeTests
{
    [Fact]
    public void Normalize_FillsLegacyZeroCommonValues()
    {
        var config = new ServerConfig
        {
            Common = new CommonConfig
            {
                CacheGops = 0,
                CacheMaxDurationMs = 0,
                JournalMaxPackets = 0,
                JournalMaxBytes = 0,
                DispatcherGroups = 0,
                SubscriberMaxPackets = 0,
                SubscriberMaxBytes = 0
            }
        };

        config.Normalize();

        var defaults = new CommonConfig();
        config.Common.CacheGops.Should().Be(defaults.CacheGops);
        config.Common.CacheMaxDurationMs.Should().Be(defaults.CacheMaxDurationMs);
        config.Common.JournalMaxPackets.Should().Be(defaults.JournalMaxPackets);
        config.Common.JournalMaxBytes.Should().Be(defaults.JournalMaxBytes);
        config.Common.DispatcherGroups.Should().Be(defaults.DispatcherGroups);
        config.Common.SubscriberMaxPackets.Should().Be(defaults.SubscriberMaxPackets);
        config.Common.SubscriberMaxBytes.Should().Be(defaults.SubscriberMaxBytes);
    }

    [Fact]
    public void Normalize_PreservesExplicitValues()
    {
        var config = new ServerConfig
        {
            Common = new CommonConfig { JournalMaxPackets = 128, SubscriberMaxBytes = 1024 }
        };

        config.Normalize();

        config.Common.JournalMaxPackets.Should().Be(128);
        config.Common.SubscriberMaxBytes.Should().Be(1024);
    }

    [Fact]
    public void Normalize_CreatesMissingCommonSection()
    {
        var config = new ServerConfig { Common = null! };

        config.Normalize();

        config.Common.Should().NotBeNull();
        config.Common.JournalMaxPackets.Should().Be(4096);
    }
}
