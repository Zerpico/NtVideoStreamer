using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia.Threading;
using NtStreamer.Client.Core;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Navigation;

namespace NtStreamer.Client.Browser;

/// <summary>
/// Syncs the app navigation with the browser address bar and history.
/// The JS side is registered in wwwroot/main.js as the "navigation" module.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserNavigationPlatform : INavigationPlatform
{
    // Browser back/forward buttons (and Alt+Left, mouse back button) are handled by the browser itself.
    public bool UsesPlatformHistory => true;

    public string? GetInitialPath() => GetPath();

    public void Initialize(Action<string> onExternalNavigation) =>
        SubscribePopState(path => Dispatcher.UIThread.Post(() => onExternalNavigation(path)));

    public void OnNavigated(string path, NavigationKind kind)
    {
        switch (kind)
        {
            case NavigationKind.Initial:
            case NavigationKind.Replace:
                // Normalizes unknown or trailing-slash paths without adding a history entry.
                ReplaceState(path);
                break;
            case NavigationKind.Push:
            case NavigationKind.Back:
            case NavigationKind.Forward:
                PushState(path);
                break;
            case NavigationKind.External:
                // The browser has already changed the URL.
                break;
        }
    }

    public void OnTitleChanged(string title) => SetTitle(AppInfo.FormatTitle(title));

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
