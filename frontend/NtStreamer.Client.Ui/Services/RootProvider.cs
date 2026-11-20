using Avalonia.Controls;

namespace NtStreamer.Client.Ui.Services;

/// <summary>
/// Root view of the app (main window or main view). Platform services (file picker, dialogs) need the
/// current <see cref="TopLevel"/>; the root is set by <see cref="App"/> when it creates the main view.
/// </summary>
public sealed class RootProvider
{
    public Control? Root { get; set; }

    /// <summary>Top level the root is attached to; null while the app has not created a view yet.</summary>
    public TopLevel? Current => Root is { } root ? TopLevel.GetTopLevel(root) : null;
}
