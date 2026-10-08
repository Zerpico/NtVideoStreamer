using System;

namespace NtStreamer.Client.Core.Services;

/// <summary>
/// Shared shell state for overlays that live above the Avalonia content. On Android the native video
/// surface is composited above the Avalonia canvas, so the shell must know when the navigation pane
/// is open over the content (to hide the native video) and must let a fullscreen player consume the
/// system back request before navigation (otherwise back would leave the page instead of fullscreen).
/// </summary>
public sealed class ShellOverlayState
{
    /// <summary>True while the minimal-mode navigation pane is open over the content.</summary>
    public bool IsNavigationPaneOpen { get; private set; }

    /// <summary>
    /// True while the navigation view is in the minimal (phone) layout: the menu is a hamburger over the
    /// content. Master pages use it to collapse into a single pane (list or detail), as on Android.
    /// </summary>
    public bool IsNavigationMinimal { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="IsNavigationPaneOpen"/> or <see cref="IsNavigationMinimal"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised on the UI thread when a back request should be handled by an overlay (a fullscreen
    /// player). Set <see cref="ShellBackRequest.Handled"/> to consume the request.
    /// </summary>
    public event EventHandler<ShellBackRequest>? BackRequested;

    /// <summary>Called by the navigation view when the pane covers the content.</summary>
    public void SetNavigationPaneOpen(bool open)
    {
        if (IsNavigationPaneOpen == open)
            return;

        IsNavigationPaneOpen = open;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called by the navigation view when its display mode enters or leaves the minimal layout.</summary>
    public void SetNavigationMinimal(bool minimal)
    {
        if (IsNavigationMinimal == minimal)
            return;

        IsNavigationMinimal = minimal;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lets a fullscreen player consume the back request. Returns true when handled.</summary>
    public bool HandleBackRequest()
    {
        var request = new ShellBackRequest();
        BackRequested?.Invoke(this, request);
        return request.Handled;
    }
}

/// <summary>Mutable result of <see cref="ShellOverlayState.HandleBackRequest"/>.</summary>
public sealed class ShellBackRequest
{
    public bool Handled { get; set; }
}
