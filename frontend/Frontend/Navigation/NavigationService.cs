using System;
using System.Collections.Generic;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Frontend.Navigation;

public interface INavigationService : INotifyPropertyChanged
{
    PageDescriptor? CurrentDescriptor { get; }

    /// <summary>View model of the current page.</summary>
    object? CurrentPage { get; }

    bool CanGoBack { get; }

    bool CanGoForward { get; }

    /// <summary>True when back/forward are handled by the platform itself (browser history).</summary>
    bool IsHistoryManagedByPlatform { get; }

    void Start();

    void NavigateTo(PageDescriptor page);

    void NavigateTo(string key);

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

public sealed class NavigationService(
    IPageRegistry registry,
    INavigationPlatform platform,
    IServiceProvider services) : ObservableObject, INavigationService
{
    private readonly Stack<PageDescriptor> _backStack = new();
    private readonly Stack<PageDescriptor> _forwardStack = new();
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

    public bool CanGoBack => _backStack.Count > 0;

    public bool CanGoForward => _forwardStack.Count > 0;

    public bool IsHistoryManagedByPlatform => platform.UsesPlatformHistory;

    public void Start()
    {
        if (_started)
            return;
        _started = true;

        var page = registry.FindByPath(platform.GetInitialPath()) ?? registry.Root;
        Show(page);
        platform.OnNavigated(page, NavigationKind.Initial);
        platform.Initialize(OnExternalNavigation);
    }

    public void NavigateTo(string key) =>
        NavigateTo(registry.FindByKey(key) ?? throw new ArgumentException($"Page '{key}' is not registered.", nameof(key)));

    public void NavigateTo(PageDescriptor page)
    {
        if (page == CurrentDescriptor)
            return;

        if (CurrentDescriptor is not null)
            _backStack.Push(CurrentDescriptor);
        _forwardStack.Clear();

        Show(page);
        platform.OnNavigated(page, NavigationKind.Push);
    }

    public bool GoBack()
    {
        if (!_backStack.TryPop(out var page))
            return false;

        if (CurrentDescriptor is not null)
            _forwardStack.Push(CurrentDescriptor);

        Show(page);
        platform.OnNavigated(page, NavigationKind.Back);
        return true;
    }

    public bool GoForward()
    {
        if (!_forwardStack.TryPop(out var page))
            return false;

        if (CurrentDescriptor is not null)
            _backStack.Push(CurrentDescriptor);

        Show(page);
        platform.OnNavigated(page, NavigationKind.Forward);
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

    private void OnExternalNavigation(string path)
    {
        var page = registry.FindByPath(path) ?? registry.Root;
        if (page == CurrentDescriptor)
            return;

        // The platform owns the history here, the local stacks only keep a rough record.
        if (CurrentDescriptor is not null)
            _backStack.Push(CurrentDescriptor);
        _forwardStack.Clear();

        Show(page);
        platform.OnNavigated(page, NavigationKind.External);
    }

    private void Show(PageDescriptor page)
    {
        // Lifetime of page view models is defined by their DI registration (singleton by default).
        CurrentPage = services.GetService(page.ViewModelType)
                      ?? throw new InvalidOperationException($"View model {page.ViewModelType} is not registered.");
        CurrentDescriptor = page;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }
}
