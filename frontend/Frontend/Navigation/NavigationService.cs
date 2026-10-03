using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Frontend.Servers;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Navigation;

public interface INavigationService : INotifyPropertyChanged
{
    PageDescriptor? CurrentDescriptor { get; }

    /// <summary>View model of the current page.</summary>
    IPage? CurrentPage { get; }

    /// <summary>Title of the current page: set by its view model (<see cref="IPage.Title"/>) or taken from the registration.</summary>
    string? CurrentTitle { get; }

    /// <summary>Server whose data the server pages show. Null while no server is registered.</summary>
    ServerSession? CurrentServer { get; }

    bool CanGoBack { get; }

    bool CanGoForward { get; }

    /// <summary>True when back/forward are handled by the platform itself (browser history).</summary>
    bool IsHistoryManagedByPlatform { get; }

    /// <summary>
    /// Raised for a page view model that will not be shown again (a left page that is not kept alive,
    /// pages of a removed server). Views of such pages should be released.
    /// </summary>
    event EventHandler<IPage>? PageClosed;

    void Start();

    /// <summary>Opens a page without a parameter (menu items).</summary>
    void NavigateTo(PageDescriptor page);

    /// <inheritdoc cref="NavigateTo(PageDescriptor)"/>
    void NavigateTo(string key);

    /// <inheritdoc cref="NavigateTo(PageDescriptor)"/>
    void NavigateTo<TViewModel>()
        where TViewModel : class, IPage;

    /// <summary>Opens a page with a parameter, e.g. <c>NavigateTo&lt;ChannelViewModel, ChannelArgs&gt;(new("42"))</c>.</summary>
    void NavigateTo<TViewModel, TArgs>(TArgs args)
        where TViewModel : class, IRoutePage<TArgs>
        where TArgs : class, IRouteArgs<TArgs>;

    /// <summary>
    /// Switches to another server: a server page is reopened for the new server (a page with a parameter is
    /// replaced by its parent page, the parameter belongs to the previous server), an app page is replaced by
    /// the root page. Adds a history entry, so back returns to the previous server.
    /// </summary>
    void SelectServer(ServerSession server);

    bool GoBack();

    bool GoForward();

    /// <summary>
    /// Handles a system back request (Android back button, Alt+Left, mouse back button).
    /// Returns true if the request was handled.
    /// </summary>
    bool HandleBackRequest();

    /// <summary>
    /// Handles a system forward request (Alt+Right, mouse forward button).
    /// Returns true if the request was handled.
    /// </summary>
    bool HandleForwardRequest();
}

public sealed class NavigationService(IPageRegistry registry, IServerRegistry servers, INavigationPlatform platform, IServiceProvider services)
    : ObservableObject, INavigationService
{
    private readonly NavigationHistory _history = new();

    // Kept-alive server page view models, to release their views when the server is removed.
    private readonly Dictionary<ServerSession, HashSet<IPage>> _serverPages = new();

    private NavigationEntry? _current;
    private bool _started;

    public PageDescriptor? CurrentDescriptor
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public IPage? CurrentPage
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

    public event EventHandler<IPage>? PageClosed;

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
        where TViewModel : class, IPage =>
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

        if (previousPage is not null)
        {
            previousPage.PropertyChanged -= OnPageTitleChanged;
            previousPage.OnNavigatedFrom();
        }

        _current = entry;
        // App pages keep the selected server, so that going back to a server page shows the same server.
        if (entry.Server is not null)
            CurrentServer = entry.Server;
        CurrentPage = page;
        CurrentDescriptor = entry.Page;
        NotifyHistoryChanged();

        page.OnNavigatedTo(this);

        // Subscribed after activation: a title set synchronously there is picked up by UpdateTitle below.
        page.PropertyChanged += OnPageTitleChanged;
        UpdateTitle();

        platform.OnNavigated(entry.Path, kind);

        if (previous is { Page.KeepAlive: false } && previousPage is not null)
            Close(previousPage);
    }

    private IPage CreatePage(NavigationEntry entry)
    {
        // Server pages come from the server scope, app pages from the root container (see PageRegistrationBuilder).
        var page = entry.Page.CreatePage(entry.Server?.Services ?? services, entry.Args);

        if (entry.Server is { } server)
        {
            if (page is IServerBound serverBound)
                serverBound.AttachServer(server.Services.GetRequiredService<ServerApi>());

            if (entry.Page.KeepAlive)
            {
                if (!_serverPages.TryGetValue(server, out var pages))
                    _serverPages[server] = pages = new HashSet<IPage>(ReferenceEqualityComparer.Instance);
                pages.Add(page);
            }
        }

        return page;
    }

    private void OnPageTitleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IPage.Title) or null or "")
            UpdateTitle();
    }

    private void UpdateTitle()
    {
        var title = CurrentPage?.Title ?? CurrentDescriptor?.Title;
        if (title == CurrentTitle)
            return;

        CurrentTitle = title;
        if (title is not null)
            platform.OnTitleChanged(title);
    }

    private void Close(IPage page)
    {
        PageClosed?.Invoke(this, page);
        page.Dispose();
    }

    private void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }
}
