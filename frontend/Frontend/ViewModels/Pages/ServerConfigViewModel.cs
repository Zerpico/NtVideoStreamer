using CommunityToolkit.Mvvm.ComponentModel;

namespace Frontend.ViewModels.Pages;

// Placeholder: values are not loaded from or saved to the server yet.
public sealed partial class ServerConfigViewModel : ServerPageViewModel
{
    [ObservableProperty]
    public partial string ServerName { get; set; } = "NtStreamer";

    [ObservableProperty]
    public partial string ApiAddress { get; set; } = "http://localhost:5000";

    [ObservableProperty]
    public partial decimal MaxChannels { get; set; } = 16;

    [ObservableProperty]
    public partial bool HardwareAcceleration { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoRestartChannels { get; set; } = true;
}
