using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// A single toast with enter/exit animations. Closing (tap anywhere, the close button, or the
/// center's auto-dismiss timer) plays the exit animation first and only then invokes
/// <see cref="AppNotification.DismissCommand"/>, which actually removes the item.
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

    private void OnTapped(object? sender, TappedEventArgs e) => Close();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void Close()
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
