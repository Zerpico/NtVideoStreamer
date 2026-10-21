using System;

namespace NtStreamer.Client.Core.Services;

/// <summary>
/// Shared shell state for overlays that live above the Avalonia content. On Android the native video
/// surface and in the browser the HTML video are composited above the Avalonia canvas, so they must
/// be hidden while the navigation pane or a modal dialog covers the content.
/// </summary>
public sealed class ShellOverlayState
{
    private int _modalCount;

    public bool IsNavigationPaneOpen { get; private set; }

    public bool IsNavigationMinimal { get; private set; }

    public bool IsModalOpen => _modalCount > 0;

    public bool IsOverlayOpen => IsNavigationPaneOpen || IsModalOpen;

    public event EventHandler? Changed;

    public event EventHandler<ShellBackRequest>? BackRequested;

    public void SetNavigationPaneOpen(bool open)
    {
        if (IsNavigationPaneOpen == open)
            return;

        IsNavigationPaneOpen = open;
        RaiseChanged();
    }

    public void SetNavigationMinimal(bool minimal)
    {
        if (IsNavigationMinimal == minimal)
            return;

        IsNavigationMinimal = minimal;
        RaiseChanged();
    }

    public IDisposable EnterModal()
    {
        _modalCount++;
        if (_modalCount == 1)
            RaiseChanged();

        return new ModalScope(this);
    }

    public bool HandleBackRequest()
    {
        var request = new ShellBackRequest();
        BackRequested?.Invoke(this, request);
        return request.Handled;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private sealed class ModalScope(ShellOverlayState owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            owner._modalCount--;
            if (owner._modalCount == 0)
                owner.RaiseChanged();
        }
    }
}

public sealed class ShellBackRequest
{
    public bool Handled { get; set; }
}
