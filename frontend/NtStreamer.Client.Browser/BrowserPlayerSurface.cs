using System;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;

namespace NtStreamer.Client.Browser;

/// <summary>
/// The Avalonia placeholder for the browser video: the real video is an HTML element over the canvas,
/// so this empty control only reserves layout space. Its rect is reported to the JS player on every
/// layout pass (arrange covers resize; LayoutUpdated also covers scrolling and transforms).
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class BrowserPlayerSurface(BrowserPlayerSession session) : Control
{
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
        session.UpdateBounds(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        session.UpdateBounds(this);
        return size;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => session.UpdateBounds(this);
}
