using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Frontend.ViewModels;

namespace Frontend.Navigation;

public sealed class NavigationService(INavigationPlatform platform) : ObservableObject
{
    private readonly Stack<PageRoute> _backStack = new();
    private readonly Stack<PageRoute> _forwardStack = new();
    private readonly Dictionary<string, ViewModelBase> _pages = new();
    private bool _started;

    public INavigationPlatform Platform { get; } = platform;

    public PageRoute? CurrentRoute
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ViewModelBase? CurrentPage
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool CanGoBack => _backStack.Count > 0;

    public bool CanGoForward => _forwardStack.Count > 0;

    public void Start()
    {
        if (_started)
            return;
        _started = true;

        var route = AppRoutes.FindByPath(Platform.GetInitialPath()) ?? AppRoutes.Root;
        Show(route);
        Platform.OnNavigated(route, NavigationKind.Initial);
        Platform.Initialize(OnExternalNavigation);
    }

    public void NavigateTo(PageRoute route)
    {
        if (route == CurrentRoute)
            return;

        if (CurrentRoute is not null)
            _backStack.Push(CurrentRoute);
        _forwardStack.Clear();

        Show(route);
        Platform.OnNavigated(route, NavigationKind.Push);
    }

    public bool GoBack()
    {
        if (!_backStack.TryPop(out var route))
            return false;

        if (CurrentRoute is not null)
            _forwardStack.Push(CurrentRoute);

        Show(route);
        Platform.OnNavigated(route, NavigationKind.Back);
        return true;
    }

    public bool GoForward()
    {
        if (!_forwardStack.TryPop(out var route))
            return false;

        if (CurrentRoute is not null)
            _backStack.Push(CurrentRoute);

        Show(route);
        Platform.OnNavigated(route, NavigationKind.Forward);
        return true;
    }

    private void OnExternalNavigation(string path)
    {
        var route = AppRoutes.FindByPath(path) ?? AppRoutes.Root;
        if (route == CurrentRoute)
            return;

        // The platform owns the history here, the local stacks only keep a rough record.
        if (CurrentRoute is not null)
            _backStack.Push(CurrentRoute);
        _forwardStack.Clear();

        Show(route);
        Platform.OnNavigated(route, NavigationKind.External);
    }

    private void Show(PageRoute route)
    {
        if (!_pages.TryGetValue(route.Key, out var page))
        {
            page = route.CreatePage();
            _pages[route.Key] = page;
        }

        CurrentRoute = route;
        CurrentPage = page;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }
}
