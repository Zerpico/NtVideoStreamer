using System.Collections.ObjectModel;
using FluentAssertions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Services.Realtime;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace FrontendShared.Tests;

public class ChannelListUpdaterTests
{
    [Fact]
    public void Added_InsertsChannel()
    {
        var items = new ObservableCollection<ChannelListItem>();

        bool rebuilt = ChannelListUpdater.Apply(
            items, Change(ChannelChangeKind.Added, "cam", channel: Channel("cam")));

        rebuilt.Should().BeTrue();
        items.Should().ContainSingle().Which.Path.Should().Be("cam");
    }

    [Fact]
    public void Updated_UpdatesChannelState()
    {
        var items = new ObservableCollection<ChannelListItem>();
        ChannelListUpdater.Apply(items, Change(ChannelChangeKind.Added, "cam", channel: Channel("cam")));

        ChannelListUpdater.Apply(
            items, Change(ChannelChangeKind.Updated, "cam", channel: Channel("cam", enabled: false)));

        ChannelListItem item = items.Should().ContainSingle().Subject;
        item.Channel.Enabled.Should().BeFalse();
        item.Channel.Status.Phase.Should().Be(ChannelPhase.Disabled);
    }

    [Fact]
    public void Rename_RemovesOldPathAndAddsNew()
    {
        var items = new ObservableCollection<ChannelListItem>();
        ChannelListUpdater.Apply(items, Change(ChannelChangeKind.Added, "old", channel: Channel("old")));

        ChannelListUpdater.Apply(
            items,
            Change(ChannelChangeKind.Updated, "new", previousPath: "old", channel: Channel("new")));

        items.Should().ContainSingle().Which.Path.Should().Be("new");
    }

    [Fact]
    public void UpdateChannel_RaisesChannelPropertyChanged()
    {
        var item = new ChannelListItem();
        item.UpdateChannel(Channel("cam", enabled: false));

        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.UpdateChannel(Channel("cam", enabled: true));

        changed.Should().Contain(nameof(ChannelListItem.Channel));
    }

    [Fact]
    public void Removed_DeletesChannel()
    {
        var items = new ObservableCollection<ChannelListItem>();
        ChannelListUpdater.Apply(items, Change(ChannelChangeKind.Added, "cam", channel: Channel("cam")));

        bool rebuilt = ChannelListUpdater.Apply(items, Change(ChannelChangeKind.Removed, "cam"));

        rebuilt.Should().BeTrue();
        items.Should().BeEmpty();
    }

    private static ChannelChangedEvent Change(
        ChannelChangeKind kind,
        string path,
        string? previousPath = null,
        ChannelInfoResponse? channel = null)
    {
        return new ChannelChangedEvent
        {
            Kind = kind,
            Path = path,
            PreviousPath = previousPath,
            Channel = channel
        };
    }

    private static ChannelInfoResponse Channel(string path, bool enabled = true)
    {
        return new ChannelInfoResponse
        {
            Path = path,
            Enabled = enabled,
            Status = new(enabled ? ChannelPhase.Live : ChannelPhase.Disabled),
            Source = new GeneratorSourceConfig { Path = path }
        };
    }

}
