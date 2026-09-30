using System;
using Frontend.Navigation;

namespace Frontend.Android;

/// <summary>
/// On the root page the system back button moves the app to the background instead of closing it.
/// </summary>
internal sealed class AndroidNavigationPlatform : INavigationPlatform
{
    public bool UsesPlatformHistory => false;

    public string? GetInitialPath() => null;

    public void Initialize(Action<string> onExternalNavigation)
    {
    }

    public void OnNavigated(PageDescriptor page, NavigationKind kind)
    {
    }

    public bool TryMoveToBackground() => MainActivity.Current?.MoveTaskToBack(true) ?? false;
}
