using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Frontend.Servers;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Navigation;

public sealed class NavigationService(
    IPageRegistry registry,
    IServerRegistry servers,
    INavigationPlatform platform,
    IServiceProvider services) : ObservableObject, INavigationService
{
    private readonly NavigationHistory _history = new();

    // Kept-alive server page view models, to release their views when the server is removed.
    private readonly Dictionary<ServerSession, HashSet<object>> _serverPages = new();

    private NavigationEntry? _current;
    private IPageTitle? _titleSource;
    private bool _started;

    public PageDescriptor? CurrentDescriptor
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public object? CurrentPage
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public string? CurrentTitle
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ServerSession? CurrentServer
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    public bool IsHistoryManagedByPlatform => platform.UsesPlatformHistory;

    public event EventHandler<object>? PageClosed;

    public void Start()
    {
        if (_started)
            return;
        _started = true;

        servers.ServerAdded += OnServerAdded;
        servers.ServerRemoved += OnServerRemoved;
        CurrentServer = servers.Servers.FirstOrDefault();

        var route = registry.FindByPath(platform.GetInitialPath()) ?? new PageRoute(registry.Root, null);
        Show(Resolve(route.Page, route.Args), NavigationKind.Initial);
        platform.Initialize(OnExternalNavigation);
    }

    public void NavigateTo(string key) =>
        NavigateTo(registry.FindByKey(key) ?? throw new ArgumentException($"Page '{key}' is not registered.", nameof(key)));

    public void NavigateTo(PageDescriptor page)
    {
        if (page.HasArgs)
            throw new ArgumentException($"Page '{page.Key}' requires a parameter of type {page.ArgsType!.Name}.", nameof(page));

        Push(Resolve(page, null), NavigationKind.Push);
    }

    public void NavigateTo<TViewModel>()
        where TViewModel : class =>
        NavigateTo(FindPage(typeof(TViewModel)));

    public void NavigateTo<TViewModel, TArgs>(TArgs args)
        where TViewModel : class, IRoutePage<TArgs>
        where TArgs : class, IRouteArgs<TArgs>
    {
        ArgumentNullException.ThrowIfNull(args);
        Push(Resolve(FindPage(typeof(TViewModel)), args), NavigationKind.Push);
    }

    public void SelectServer(ServerSession server)
    {
        var isOnServerPage = CurrentDescriptor is { Scope: PageScope.Server };
        if (server == CurrentServer && isOnServerPage)
            return;

        var page = isOnServerPage ? WithoutArgs(CurrentDescriptor!) : registry.Root;
        CurrentServer = server;
        Push(Resolve(page, null), NavigationKind.Push);
    }

    public bool GoBack()
    {
        if (!_history.TryGoBack(_current, out var entry))
            return false;

        Show(entry, NavigationKind.Back);
        return true;
    }

    public bool GoForward()
    {
        if (!_history.TryGoForward(_current, out var entry))
            return false;

        Show(entry, NavigationKind.Forward);
        return true;
    }

    public bool HandleBackRequest()
    {
        // In the browser the history belongs to the browser itself.
        if (IsHistoryManagedByPlatform)
            return false;

        return GoBack() || platform.TryMoveToBackground();
    }

    public bool HandleForwardRequest() => !IsHistoryManagedByPlatform && GoForward();

    // The platform owns the history here, the local stacks only keep a rough record.
    private void OnExternalNavigation(string path)
    {
        var route = registry.FindByPath(path) ?? new PageRoute(registry.Root, null);
        Push(Resolve(route.Page, route.Args), NavigationKind.External);
    }

    private void OnServerAdded(object? sender, ServerSession server) => CurrentServer ??= server;

    private void OnServerRemoved(object? sender, ServerSession server)
    {
        _history.Remove(server);

        if (CurrentServer == server)
            CurrentServer = servers.Servers.FirstOrDefault();

        if (_current is { } current && current.Server == server)
            Show(Resolve(WithoutArgs(current.Page), null), NavigationKind.Replace);
        else
            NotifyHistoryChanged();

        if (_serverPages.Remove(server, out var pages))
        {
            foreach (var page in pages)
                PageClosed?.Invoke(this, page);
        }
    }

    private PageDescriptor FindPage(Type viewModelType) =>
        registry.FindByViewModel(viewModelType)
        ?? throw new ArgumentException($"No page is registered for {viewModelType.Name}.");

    /// <summary>A parameter belongs to its server; on another server the parent page is shown instead.</summary>
    private PageDescriptor WithoutArgs(PageDescriptor page) =>
        !page.HasArgs ? page
        : page.ParentKey is { } parent ? registry.FindByKey(parent)! : registry.Root;

    /// <summary>Binds a page to the current server. Without a server, server pages fall back to an app page.</summary>
    private NavigationEntry Resolve(PageDescriptor page, IRouteArgs? args)
    {
        if (page.HasArgs != args is not null)
            throw new ArgumentException(page.HasArgs
                ? $"Page '{page.Key}' requires a parameter of type {page.ArgsType!.Name}."
                : $"Page '{page.Key}' does not take a parameter.");

        if (args is not null && args.GetType() != page.ArgsType)
            throw new ArgumentException($"Page '{page.Key}' takes {page.ArgsType!.Name}, not {args.GetType().Name}.");

        if (page.Scope == PageScope.App)
            return new NavigationEntry(page, null, args);

        if (CurrentServer is { } server)
            return new NavigationEntry(page, server, args);

        return new NavigationEntry(
            registry.NoServerPage ?? throw new InvalidOperationException("No server is selected and no app page is registered."),
            null,
            null);
    }

    private void Push(NavigationEntry entry, NavigationKind kind)
    {
        if (entry == _current)
            return;

        _history.Push(_current);
        Show(entry, kind);
    }

    private void Show(NavigationEntry entry, NavigationKind kind)
    {
        var previous = _current;
        var previousPage = CurrentPage;
        var page = CreatePage(entry);

        (previousPage as INavigationAware)?.OnNavigatedFrom();
        if (_titleSource is not null)
            _titleSource.PropertyChanged -= OnPageTitleChanged;
        _titleSource = null;

        _current = entry;
        // App pages keep the selected server, so that going back to a server page shows the same server.
        if (entry.Server is not null)
            CurrentServer = entry.Server;
        CurrentPage = page;
        CurrentDescriptor = entry.Page;
        NotifyHistoryChanged();

        if (page is INavigationAware aware)
        {
            aware.OnAttached(this);
            aware.OnNavigatedTo();
        }

        // Subscribed after activation: a title set synchronously there is picked up by UpdateTitle below.
        _titleSource = page as IPageTitle;
        if (_titleSource is not null)
            _titleSource.PropertyChanged += OnPageTitleChanged;
        UpdateTitle();

        platform.OnNavigated(entry.Path, kind);

        if (previous is { Page.KeepAlive: false } && previousPage is not null)
            Close(previousPage);
    }

    private object CreatePage(NavigationEntry entry)
    {
        // Server pages come from the server scope, app pages from the root container (see PageRegistrationBuilder).
        var page = entry.Page.CreateViewModel(entry.Server?.Services ?? services);

        if (entry.Args is { } args)
            ((IRoutePage)page).SetArgs(args);

        if (entry.Server is { } server)
        {
            if (page is IServerBound serverBound)
                serverBound.AttachServer(server.Services.GetRequiredService<ServerApi>());

            if (entry.Page.KeepAlive)
            {
                if (!_serverPages.TryGetValue(server, out var pages))
                    _serverPages[server] = pages = new HashSet<object>(ReferenceEqualityComparer.Instance);
                pages.Add(page);
            }
        }

        return page;
    }

    private void OnPageTitleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IPageTitle.Title) or null or "")
            UpdateTitle();
    }

    private void UpdateTitle()
    {
        var title = _titleSource?.Title ?? CurrentDescriptor?.Title;
        if (title == CurrentTitle)
            return;

        CurrentTitle = title;
        if (title is not null)
            platform.OnTitleChanged(title);
    }

    private void Close(object page)
    {
        PageClosed?.Invoke(this, page);
        (page as IDisposable)?.Dispose();
    }

    private void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }
}
