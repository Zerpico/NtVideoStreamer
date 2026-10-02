using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Frontend.Models;

namespace Frontend.ViewModels.Pages;

public sealed partial class ChannelViewModel : ServerPageViewModel<ChannelArgs>
{    
    [ObservableProperty]
    public partial ChannelItem? Channel { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    public ChannelViewModel()
    {
        int i = 9;
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        Channel = Args.Preview;
        Title = Channel?.Name;

        IsLoading = true;
        try
        {
            // Placeholder for Api.Http.GetFromJsonAsync($"api/channels/{Args.Id}", ...).
            await Task.Delay(300, cancellationToken);
            Channel = SampleChannels.All.FirstOrDefault(c => c.Id == Args.Id)
                      ?? throw new InvalidOperationException($"Channel '{Args.Id}' not found on {Server?.Name}.");
            Title = Channel.Name;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
