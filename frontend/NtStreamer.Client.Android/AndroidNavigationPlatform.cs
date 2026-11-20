using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Android;

/// <summary>
/// On the root page the system back button moves the app to the background instead of closing it.
/// </summary>
internal sealed class AndroidNavigationPlatform : InAppNavigationPlatform
{
    public override bool TryMoveToBackground() => MainActivity.Current?.MoveTaskToBack(true) ?? false;
}
