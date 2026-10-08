using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Models.Navigation;

namespace NtStreamer.Client.Core.Services;

public sealed class NavigationService(PageRegistry registry, IServerRegistry servers, INavigationPlatform platform, IServiceProvider services)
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

    public void NavigateTo(string key, IRouteArgs? args)
    {
        var page = registry.FindByKey(key) ?? throw new ArgumentException($"Page '{key}' is not registered.", nameof(key));
        Push(Resolve(page, args), NavigationKind.Push);
    }

    public void NavigateTo(PageDescriptor page)
    {
        if (page.RequiresArgs)
            throw new ArgumentException($"Page '{page.Key}' requires a parameter of type {page.ArgsType!.Name}.", nameof(page));

        Push(Resolve(page, null), NavigationKind.Push);
    }

    public void ReplaceCurrent(string key, IRouteArgs? args = null)
    {
        var page = registry.FindByKey(key) ?? throw new ArgumentException($"Page '{key}' is not registered.", nameof(key));
        var entry = Resolve(page, args);
        if (entry == _current)
            return;

        // The replaced page is dropped rather than pushed back, and forward history dies with it:
        // a finished flow has no "forward" anymore.
        _history.ClearForward();
        Show(entry, NavigationKind.Replace);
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

    /// <summary>A parameter belongs to its server; on another server the parent page is shown instead.</summary>
    private PageDescriptor WithoutArgs(PageDescriptor page) =>
        !page.RequiresArgs ? page
        : page.ParentKey is { } parent ? registry.FindByKey(parent)! : registry.Root;

    /// <summary>Binds a page to the current server. Without a server, server pages fall back to an app page.</summary>
    private NavigationEntry Resolve(PageDescriptor page, IRouteArgs? args)
    {
        ValidateArgs(page, args);

        if (page.Scope == PageScope.App)
            return new NavigationEntry(page, null, args);

        if (CurrentServer is { } server)
            return new NavigationEntry(page, server, args);

        // A server page but no server yet: fall back to an app page without a parameter.
        var fallback = registry.NoServerPage ??
            throw new InvalidOperationException("No server is selected and no app page is registered.");
        return new NavigationEntry(fallback, null, null);
    }

    /// <summary>Checks that the parameter matches the page: present if required, otherwise absent or of the declared type.</summary>
    private static void ValidateArgs(PageDescriptor page, IRouteArgs? args)
    {
        if (args is null)
        {
            if (page.RequiresArgs)
                throw new ArgumentException($"Page '{page.Key}' requires a parameter of type {page.ArgsType!.Name}.");
            return;
        }

        if (page.ArgsType is null)
            throw new ArgumentException($"Page '{page.Key}' does not take a parameter.");

        if (args.GetType() != page.ArgsType)
            throw new ArgumentException($"Page '{page.Key}' takes {page.ArgsType.Name}, not {args.GetType().Name}.");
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
        // Master page re-route: the same page of the same server, only the parameter changed.
        // Keep the view model (and its polling) and move the selection instead of re-creating the page.
        if (_current is { } reentry && reentry.Page == entry.Page && reentry.Server == entry.Server
            && CurrentPage is IReroutablePage reroutable)
        {
            _current = entry;
            CurrentDescriptor = entry.Page;
            reroutable.OnRouteChanged(entry.Args);
            NotifyHistoryChanged();
            UpdateTitle();
            platform.OnNavigated(entry.Path, kind);
            return;
        }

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

        page.OnNavigatedTo();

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

        page.Initialize(new PageContext(
            this,
            services.GetRequiredService<INotificationCenter>(),
            entry.Server?.Services.GetRequiredService<ServerApi>(),
            entry.Args));

        if (entry.Server is { } server && entry.Page.KeepAlive)
        {
            if (!_serverPages.TryGetValue(server, out var pages))
                _serverPages[server] = pages = new HashSet<IPage>(ReferenceEqualityComparer.Instance);
            pages.Add(page);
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
