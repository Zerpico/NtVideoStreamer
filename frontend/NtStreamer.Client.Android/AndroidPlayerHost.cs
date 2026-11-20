using Android.Content;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Platform;

namespace NtStreamer.Client.Android;

/// <summary>
/// Hosts the native ExoPlayer view inside the Avalonia visual tree. ExoPlayer renders into a real
/// Android PlayerView, which Avalonia places as a native child of the app window.
/// </summary>
internal sealed class AndroidPlayerHost(AndroidPlayerSession session) : NativeControlHost
{
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var context = (parent as AndroidViewControlHandle)?.View?.Context
                      ?? MainActivity.Current
                      ?? global::Android.App.Application.Context;

        var view = session.CreateNativeView(context);
        session.AttachPlayer(context);
        return new AndroidViewControlHandle(view);
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        base.DestroyNativeControlCore(control);
        (control as AndroidViewControlHandle)?.Destroy();
    }
}
