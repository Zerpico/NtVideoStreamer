using System;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Navigation;

namespace NtStreamer.Client.Core.Services;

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
