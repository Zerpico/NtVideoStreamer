using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.ViewModels.Pages;

// Placeholder: static sample data until the server API exists.
public sealed partial class ServerMonitorViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "server-monitor";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial SystemMetricsResponse? Metrics { get; private set; }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        try
        {
            Metrics = await Api.Client.GetSystemMetricsAsync(cancellationToken);
        }
        finally
        {
            IsLoading = false;
        }
    }
}
