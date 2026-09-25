using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mse.Tests.TestDoubles;
using NtStreamer.Application.Mse;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Configuration;

namespace Mse.Tests;

/// <summary>
/// Реестр делит один муксер между клиентами с одинаковым нормализованным набором треков
/// ("0,1" == "1,0") и создаёт разные для разных наборов; после ухода последнего клиента
/// экземпляр уничтожается.
/// </summary>
public class MseMuxerRegistryTests
{
    private static FakeMediaChannel Channel() => new("ch0",
        new FakeH264VideoTrack(null, null) { Index = 0, TrackId = "v0" },
        new OpusTrack { Index = 1, TrackId = "a1" });

    private static Fmp4MuxerFactory Factory() =>
        new(Options.Create(new MuxerConfig { Fmp4FragmentMs = 0 }));

    [Fact]
    public void Acquire_NormalizedSameSet_ReturnsSameInstance()
    {
        var channel = Channel();
        var registry = new MseMuxerRegistry(NullLoggerFactory.Instance);
        var factory = Factory();

        var first = registry.Acquire(channel, factory, new[] { 0, 1 });
        var second = registry.Acquire(channel, factory, new[] { 1, 0 });

        second.Should().BeSameAs(first);
        channel.SubscriberCount.Should().Be(1, "one subscription/muxer serves both clients");

        registry.Release(channel.Path, first);
        registry.Release(channel.Path, second);
    }

    [Fact]
    public void Acquire_DifferentSets_CreateDifferentInstances()
    {
        var channel = Channel();
        var registry = new MseMuxerRegistry(NullLoggerFactory.Instance);
        var factory = Factory();

        var videoOnly = registry.Acquire(channel, factory, new[] { 0 });
        var audioOnly = registry.Acquire(channel, factory, new[] { 1 });

        audioOnly.Should().NotBeSameAs(videoOnly);
        channel.SubscriberCount.Should().Be(2);

        registry.Release(channel.Path, videoOnly);
        registry.Release(channel.Path, audioOnly);
    }

    [Fact]
    public void Release_LastClient_DisposesAndAllowsRecreation()
    {
        var channel = Channel();
        var registry = new MseMuxerRegistry(NullLoggerFactory.Instance);
        var factory = Factory();

        var first = registry.Acquire(channel, factory, new[] { 0, 1 });
        registry.Release(channel.Path, first);

        var second = registry.Acquire(channel, factory, new[] { 0, 1 });

        second.Should().NotBeSameAs(first);
        registry.Release(channel.Path, second);
    }
}
