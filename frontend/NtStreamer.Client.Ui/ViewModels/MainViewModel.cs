using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Models.Navigation;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Services;
using NtStreamer.Client.Ui.ViewModels.Pages;

namespace NtStreamer.Client.Ui.ViewModels;

public sealed partial class MainViewModel : ViewModelBase
{
    private readonly PageRegistry _registry;
    private readonly IUiDispatcher _dispatcher;

    public MainViewModel(INavigationService navigation, PageRegistry registry, IServerRegistry servers, IUiDispatcher dispatcher, INotificationCenter notifications, ShellOverlayState shellState)
    {
        _registry = registry;
        _dispatcher = dispatcher;
        Navigation = navigation;
        Notifications = notifications;
        ShellOverlayState = shellState;
        Servers = servers.Servers;
        IsServerSelectorVisible = !servers.IsFixed;

        // With a fixed server (browser) there is nothing to manage on the server list page.
        var pages = registry.Pages.Where(p => !servers.IsFixed || p.Key != ServersViewModel.PageKey).ToArray();
        MenuItems = pages.Where(p => p.Placement == MenuPlacement.Main).ToArray();
        FooterMenuItems = pages.Where(p => p.Placement == MenuPlacement.Footer).ToArray();

        Navigation.PropertyChanged += OnNavigationPropertyChanged;
    }

    public INavigationService Navigation { get; }

    /// <summary>App-level toast notifications for the shell overlay.</summary>
    public INotificationCenter Notifications { get; }

    /// <summary>Shared shell state for overlays above the content (native video).</summary>
    public ShellOverlayState ShellOverlayState { get; }

    public IReadOnlyList<PageDescriptor> MenuItems { get; }

    public IReadOnlyList<PageDescriptor> FooterMenuItems { get; }

    public ReadOnlyObservableCollection<ServerSession> Servers { get; }

    public bool IsServerSelectorVisible { get; }

    public string AppTitle => AppInfo.Name;

    public string Title => Navigation.CurrentTitle ?? AppTitle;

    public string WindowTitle => AppInfo.FormatTitle(Navigation.CurrentTitle);

    /// <summary>
    /// Menu item highlighted for the current page; a page outside the menu (e.g. a channel) highlights its parent item
    /// (the channel list). Follows the navigation only: pages are opened by <see cref="OpenMenuItemCommand"/>.
    /// </summary>
    /// <remarks>
    /// Bound two-way because NavigationView selects the clicked item itself. A selection that the navigation did not
    /// accept (a server page without a server is replaced by the server list) is reverted after NavigationView
    /// has finished changing it.
    /// </remarks>
    public PageDescriptor? SelectedMenuItem
    {
        get
        {
            var page = Navigation.CurrentDescriptor;
            if (page?.ParentKey is { } parent)
                page = _registry.FindByKey(parent);

            return page is not null && (MenuItems.Contains(page) || FooterMenuItems.Contains(page)) ? page : null;
        }
        set
        {
            if (value != SelectedMenuItem)
                _dispatcher.Post(() => OnPropertyChanged(nameof(SelectedMenuItem)));
        }
    }

    public ServerSession? SelectedServer
    {
        get => Navigation.CurrentServer;
        set
        {
            if (value is not null)
                Navigation.SelectServer(value);
        }
    }

    /// <summary>Click on a menu item, also on the already highlighted one (opens the channel list from a channel page).</summary>
    [RelayCommand]
    private void OpenMenuItem(PageDescriptor page)
    {
        if (page != Navigation.CurrentDescriptor)
            Navigation.NavigateTo(page);
        else if (page.HasArgs && ShellOverlayState.IsNavigationMinimal)
            Navigation.NavigateTo(page.Key, null);
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(INavigationService.CurrentDescriptor):
                OnPropertyChanged(nameof(SelectedMenuItem));
                break;
            case nameof(INavigationService.CurrentTitle):
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(WindowTitle));
                break;
            case nameof(INavigationService.CurrentServer):
                OnPropertyChanged(nameof(SelectedServer));
                break;
        }
    }
}
