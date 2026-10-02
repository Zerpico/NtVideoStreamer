using System.Collections.Generic;
using CommunityToolkit.Mvvm.Input;
using Frontend.Models;

namespace Frontend.ViewModels.Pages;

public sealed partial class ChannelsViewModel : ServerPageViewModel
{
    public IReadOnlyList<ChannelItem> Channels => SampleChannels.All;

    [RelayCommand]
    private void Open(ChannelItem channel) =>
        Navigation.NavigateTo<ChannelViewModel, ChannelArgs>(new ChannelArgs(channel.Id, channel));
}
