using FluentAssertions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Core.Tests;

public class MuxerConfigNormalizeTests
{
    [Fact]
    public void CreateDefault_ContainsSafeSegmentedDeliveryDefaults()
    {
        var config = new ServerConfig().CreateDefault();

        config.Muxer.SegmentDurationMs.Should().Be(2000);
        config.Muxer.WindowSegments.Should().Be(8);
        config.Muxer.IdleTimeoutSeconds.Should().Be(60);
        config.Muxer.MaxTotalSegmentBytes.Should().Be(256L * 1024 * 1024);
        config.Muxer.MaxActiveStreams.Should().Be(64);
        config.Muxer.Fmp4FragmentMs.Should().Be(500);
        config.Muxer.WebmClusterMs.Should().Be(1000);
    }

    [Fact]
    public void Normalize_PreservesExplicitSegmentedAndLegacyValues()
    {
        var config = new ServerConfig
        {
            Muxer = new MuxerConfig
            {
                SegmentDurationMs = 3000,
                WindowSegments = 12,
                IdleTimeoutSeconds = 120,
                MaxTotalSegmentBytes = 64L * 1024 * 1024,
                MaxActiveStreams = 10,
                Fmp4FragmentMs = 250,
                WebmClusterMs = 1500
            }
        };

        config.Normalize().Should().BeFalse();
        config.Muxer.SegmentDurationMs.Should().Be(3000);
        config.Muxer.WindowSegments.Should().Be(12);
        config.Muxer.IdleTimeoutSeconds.Should().Be(120);
        config.Muxer.MaxTotalSegmentBytes.Should().Be(64L * 1024 * 1024);
        config.Muxer.MaxActiveStreams.Should().Be(10);
        config.Muxer.Fmp4FragmentMs.Should().Be(250);
        config.Muxer.WebmClusterMs.Should().Be(1500);
    }

    [Fact]
    public void Normalize_ReplacesInvalidMuxerValuesWithDefaults()
    {
        var defaults = new MuxerConfig();
        var config = new ServerConfig
        {
            Muxer = new MuxerConfig
            {
                SegmentDurationMs = 0,
                WindowSegments = 1,
                IdleTimeoutSeconds = -5,
                MaxTotalSegmentBytes = 0,
                MaxActiveStreams = 0,
                Fmp4FragmentMs = 0,
                WebmClusterMs = 0
            }
        };

        config.Normalize().Should().BeTrue();
        config.Muxer.SegmentDurationMs.Should().Be(defaults.SegmentDurationMs);
        config.Muxer.WindowSegments.Should().Be(defaults.WindowSegments);
        config.Muxer.IdleTimeoutSeconds.Should().Be(defaults.IdleTimeoutSeconds);
        config.Muxer.MaxTotalSegmentBytes.Should().Be(defaults.MaxTotalSegmentBytes);
        config.Muxer.MaxActiveStreams.Should().Be(defaults.MaxActiveStreams);
        config.Muxer.Fmp4FragmentMs.Should().Be(defaults.Fmp4FragmentMs);
        config.Muxer.WebmClusterMs.Should().Be(defaults.WebmClusterMs);
    }

    [Fact]
    public void Normalize_CreatesMissingMuxerSection()
    {
        var config = new ServerConfig { Muxer = null! };

        config.Normalize();

        config.Muxer.Should().NotBeNull();
        config.Muxer.SegmentDurationMs.Should().Be(2000);
    }
}
