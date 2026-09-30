using System;

namespace Frontend.Navigation;

public enum NavigationKind
{
    /// <summary>First page shown after the app starts.</summary>
    Initial,

    /// <summary>A new page was opened from the app (menu, link).</summary>
    Push,

    /// <summary>In-app back navigation.</summary>
    Back,

    /// <summary>In-app forward navigation.</summary>
    Forward,

    /// <summary>Navigation initiated by the platform (e.g. browser back/forward buttons).</summary>
    External,
}

/// <summary>
/// Platform-specific part of the navigation (browser history, Android back button, ...).
/// </summary>
public interface INavigationPlatform
{
    /// <summary>
    /// When true, back/forward are driven by the platform history (browser), and the app must not
    /// handle back requests itself.
    /// </summary>
    bool UsesPlatformHistory { get; }

    /// <summary>Path the app was started with (e.g. "/channels" from the browser address bar).</summary>
    string? GetInitialPath();

    /// <summary>Subscribes to navigation initiated by the platform. The callback receives a path.</summary>
    void Initialize(Action<string> onExternalNavigation);

    void OnNavigated(PageRoute route, NavigationKind kind);

    /// <summary>
    /// Called when back is requested on the root page. Returns true if the platform handled it
    /// (for example, Android moves the app to the background).
    /// </summary>
    bool TryMoveToBackground();
}

public sealed class DefaultNavigationPlatform : INavigationPlatform
{
    public bool UsesPlatformHistory => false;

    public string? GetInitialPath() => null;

    public void Initialize(Action<string> onExternalNavigation)
    {
    }

    public void OnNavigated(PageRoute route, NavigationKind kind)
    {
    }

    public bool TryMoveToBackground() => false;
}

public static class NavigationPlatform
{
    /// <summary>
    /// Set by the platform head project before the Avalonia app is initialized.
    /// </summary>
    public static INavigationPlatform Current { get; set; } = new DefaultNavigationPlatform();
}
