using System.Collections.Generic;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.ViewModels.Pages;

public sealed partial class ChannelsViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "channels";

    public IReadOnlyList<ChannelItem> Channels => SampleChannels.All;

    [RelayCommand]
    private void Open(ChannelItem channel) =>
        Navigation.NavigateTo<ChannelViewModel, ChannelArgs>(new ChannelArgs(channel.Id, channel));
}
