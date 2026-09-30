using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia.Threading;
using Frontend.Navigation;

namespace Frontend.Browser;

/// <summary>
/// Syncs the app navigation with the browser address bar and history.
/// The JS side is registered in wwwroot/main.js as the "navigation" module.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserNavigationPlatform : INavigationPlatform
{
    private const string AppTitle = "NtStreamer";

    // Browser back/forward buttons (and Alt+Left, mouse back button) are handled by the browser itself.
    public bool UsesPlatformHistory => true;

    public string? GetInitialPath() => GetPath();

    public void Initialize(Action<string> onExternalNavigation) =>
        SubscribePopState(path => Dispatcher.UIThread.Post(() => onExternalNavigation(path)));

    public void OnNavigated(PageDescriptor page, NavigationKind kind)
    {
        SetTitle($"{page.Title} — {AppTitle}");

        switch (kind)
        {
            case NavigationKind.Initial:
                // Normalizes unknown or trailing-slash paths without adding a history entry.
                ReplaceState(page.Path);
                break;
            case NavigationKind.Push:
            case NavigationKind.Back:
            case NavigationKind.Forward:
                PushState(page.Path);
                break;
            case NavigationKind.External:
                // The browser has already changed the URL.
                break;
        }
    }

    public bool TryMoveToBackground() => false;

    [JSImport("getPath", "navigation")]
    private static partial string GetPath();

    [JSImport("pushState", "navigation")]
    private static partial void PushState(string path);

    [JSImport("replaceState", "navigation")]
    private static partial void ReplaceState(string path);

    [JSImport("setTitle", "navigation")]
    private static partial void SetTitle(string title);

    [JSImport("subscribePopState", "navigation")]
    private static partial void SubscribePopState([JSMarshalAs<JSType.Function<JSType.String>>] Action<string> callback);
}
