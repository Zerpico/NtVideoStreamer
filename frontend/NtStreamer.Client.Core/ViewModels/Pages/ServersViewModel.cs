using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.ViewModels.Pages;

/// <summary>App page: list of servers, adding and removing them.</summary>
public sealed partial class ServersViewModel(IServerRegistry servers) : PageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "servers";

    public ReadOnlyObservableCollection<ServerSession> Servers => servers.Servers;

    public bool CanEdit => !servers.IsFixed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewName { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial string NewAddress { get; set; } = "";

    private bool CanAdd() => CanEdit && TryParseAddress(NewAddress, out _);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        if (!TryParseAddress(NewAddress, out var address))
            return;

        var name = string.IsNullOrWhiteSpace(NewName) ? address.Authority : NewName.Trim();
        var server = servers.Add(name, address);
        NewName = "";
        NewAddress = "";
        Navigation.SelectServer(server);
    }

    [RelayCommand]
    private void Open(ServerSession server) => Navigation.SelectServer(server);

    [RelayCommand]
    private void Remove(ServerSession server) => servers.Remove(server);

    private static bool TryParseAddress(string text, out Uri address) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out address!) &&
        (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);
}
