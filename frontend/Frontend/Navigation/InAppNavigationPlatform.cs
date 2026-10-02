using System;

namespace Frontend.Navigation;

/// <summary>
/// Navigation platform without URLs: the history is kept by the app itself (Desktop, mobile).
/// Platforms with their own behavior derive from it.
/// </summary>
public class InAppNavigationPlatform : INavigationPlatform
{
    public bool UsesPlatformHistory => false;

    public string? GetInitialPath() => null;

    public void Initialize(Action<string> onExternalNavigation)
    {
    }

    public void OnNavigated(string path, NavigationKind kind)
    {
    }

    public virtual void OnTitleChanged(string title)
    {
    }

    public virtual bool TryMoveToBackground() => false;
}
