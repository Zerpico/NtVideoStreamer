using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia.Threading;
using Frontend.Navigation;
using Frontend.Servers;
using Frontend.ViewModels.Pages;

namespace Frontend.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly IPageRegistry _registry;

    public MainViewModel(INavigationService navigation, IPageRegistry registry, IServerRegistry servers)
    {
        _registry = registry;
        Navigation = navigation;
        Servers = servers.Servers;
        IsServerSelectorVisible = !servers.IsFixed;

        // With a fixed server (browser) there is nothing to manage on the server list page.
        var pages = registry.Pages.Where(p => !servers.IsFixed || p.ViewModelType != typeof(ServersViewModel)).ToArray();
        MenuItems = pages.Where(p => p.Placement == MenuPlacement.Main).ToArray();
        FooterMenuItems = pages.Where(p => p.Placement == MenuPlacement.Footer).ToArray();

        Navigation.PropertyChanged += OnNavigationPropertyChanged;
    }

    public INavigationService Navigation { get; }

    public IReadOnlyList<PageDescriptor> MenuItems { get; }

    public IReadOnlyList<PageDescriptor> FooterMenuItems { get; }

    public ReadOnlyObservableCollection<ServerSession> Servers { get; }

    public bool IsServerSelectorVisible { get; }

    public string AppTitle => "NtStreamer";

    public string Title => Navigation.CurrentTitle ?? AppTitle;

    /// <summary>
    /// Bound to the NavigationView selection. Typed as object because NavigationView may push
    /// its own item containers into this property.
    /// A page outside the menu (e.g. a channel) highlights its parent item (the channel list).
    /// </summary>
    public object? SelectedMenuItem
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
            if (value is not PageDescriptor page)
                return;

            // The highlighted parent item is not a request to leave the child page; a click on it is handled by OnMenuItemInvoked.
            if (page != Navigation.CurrentDescriptor && page == SelectedMenuItem)
                return;

            Navigation.NavigateTo(page);

            // Without a server a server page is replaced by the server list; move the menu selection there.
            if (Navigation.CurrentDescriptor != page)
                Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(SelectedMenuItem)));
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
    public void OnMenuItemInvoked(PageDescriptor page)
    {
        if (page != Navigation.CurrentDescriptor)
            Navigation.NavigateTo(page);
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
                break;
            case nameof(INavigationService.CurrentServer):
                OnPropertyChanged(nameof(SelectedServer));
                break;
        }
    }
}
