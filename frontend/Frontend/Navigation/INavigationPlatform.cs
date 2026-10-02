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

    /// <summary>The current page was replaced without a new history entry (e.g. its server was removed).</summary>
    Replace,
}

/// <summary>
/// Platform-specific part of the navigation (browser history, Android back button, ...).
/// Registered in DI by each platform head project.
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

    /// <summary>Called after each navigation with the URL path of the new page, e.g. "/channels/42".</summary>
    void OnNavigated(string path, NavigationKind kind);

    /// <summary>Called when the title of the current page changes (after navigation or when the page sets its own title).</summary>
    void OnTitleChanged(string title);

    /// <summary>
    /// Called when back is requested on the root page. Returns true if the platform handled it
    /// (for example, Android moves the app to the background).
    /// </summary>
    bool TryMoveToBackground();
}
