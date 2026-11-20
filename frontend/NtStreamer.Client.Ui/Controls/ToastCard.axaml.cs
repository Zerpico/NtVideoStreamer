using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// A single toast with enter/exit animations. Closing is triggered from XAML via
/// <c>CallMethodAction</c> ("Close"): a tap anywhere, the close button, or the center's
/// auto-dismiss timer. The exit animation is played first and only then
/// <see cref="AppNotification.DismissCommand"/> is invoked, which actually removes the item.
/// </summary>
public partial class ToastCard : UserControl
{
    private const double SlideOffset = -16;
    private const int AnimationMs = 180;

    private bool _closing;

    public ToastCard()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Start off-screen above and transparent, then animate in after the first layout pass.
        Card.Opacity = 0;
        Card.RenderTransform = new TranslateTransform(0, SlideOffset);

        Dispatcher.UIThread.Post(
            () =>
            {
                Card.Opacity = 1;
                Card.RenderTransform = new TranslateTransform(0, 0);
            },
            DispatcherPriority.Background);
    }

    /// <summary>Plays the exit animation and then dismisses the notification. Called from XAML (see the type remarks).</summary>
    public async void Close()
    {
        if (_closing)
            return;

        _closing = true;

        Card.Opacity = 0;
        Card.RenderTransform = new TranslateTransform(0, SlideOffset);

        await Task.Delay(AnimationMs);

        if (DataContext is AppNotification notification)
            notification.DismissCommand.Execute(null);
    }
}
