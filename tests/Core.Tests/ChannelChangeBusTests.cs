using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Realtime;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Core.Tests;

/// <summary>
/// Шина изменений каналов: серия операций над одним путём должна уходить клиенту одним событием
/// с финальным состоянием, а добавление с последующим удалением - не уходить вовсе.
/// </summary>
public class ChannelChangeBusTests
{
    [Fact]
    public async Task UpdatesForSamePath_AreCoalesced()
    {
        ChannelChangeBus bus = CreateBus();

        bus.Publish(new ChannelChange("cam", ChannelChangeKind.Updated));
        bus.Publish(new ChannelChange("cam", ChannelChangeKind.Updated));

        IReadOnlyList<ChannelChange> result = await ReadAvailableAsync(bus);

        result.Should().ContainSingle();
        result[0].Path.Should().Be("cam");
        result[0].Kind.Should().Be(ChannelChangeKind.Updated);
    }

    [Fact]
    public async Task AddedThenUpdated_StaysAdded()
    {
        ChannelChangeBus bus = CreateBus();

        bus.Publish(new ChannelChange("cam", ChannelChangeKind.Added));
        bus.Publish(new ChannelChange("cam", ChannelChangeKind.Updated));

        IReadOnlyList<ChannelChange> result = await ReadAvailableAsync(bus);

        result.Should().ContainSingle();
        result[0].Kind.Should().Be(ChannelChangeKind.Added);
    }

    [Fact]
    public async Task AddedThenRemoved_ProducesNothing()
    {
        ChannelChangeBus bus = CreateBus();

        bus.Publish(new ChannelChange("cam", ChannelChangeKind.Added));
        bus.Publish(new ChannelChange("cam", ChannelChangeKind.Removed));

        IReadOnlyList<ChannelChange> result = await ReadAvailableAsync(bus);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Rename_AbsorbsRemovedOldPath()
    {
        ChannelChangeBus bus = CreateBus();

        bus.Publish(new ChannelChange("old", ChannelChangeKind.Removed));
        bus.Publish(new ChannelChange("new", ChannelChangeKind.Updated, "old"));
        bus.Publish(new ChannelChange("new", ChannelChangeKind.Updated));

        IReadOnlyList<ChannelChange> result = await ReadAvailableAsync(bus);

        result.Should().ContainSingle();
        result[0].Path.Should().Be("new");
        result[0].PreviousPath.Should().Be("old");
        result[0].Kind.Should().Be(ChannelChangeKind.Updated);
    }

    [Fact]
    public async Task DifferentPaths_AreKeptSeparately()
    {
        ChannelChangeBus bus = CreateBus();

        bus.Publish(new ChannelChange("a", ChannelChangeKind.Updated));
        bus.Publish(new ChannelChange("b", ChannelChangeKind.Updated));

        IReadOnlyList<ChannelChange> result = await ReadAvailableAsync(bus);

        result.Should().HaveCount(2);
        result.Select(c => c.Path).Should().BeEquivalentTo(["a", "b"]);
    }

    private static ChannelChangeBus CreateBus()
    {
        return new ChannelChangeBus(
            Options.Create(new RealtimeConfig { ChannelChangeDebounceMs = 0 }),
            NullLogger<ChannelChangeBus>.Instance);
    }

    private static async Task<IReadOnlyList<ChannelChange>> ReadAvailableAsync(ChannelChangeBus bus)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var result = new List<ChannelChange>();

        try
        {
            await foreach (ChannelChange change in bus.ReadAllAsync(cts.Token))
                result.Add(change);
        }
        catch (OperationCanceledException)
        {
        }

        return result;
    }
}
