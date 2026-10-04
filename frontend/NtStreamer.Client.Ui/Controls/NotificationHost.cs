using Avalonia;
using Avalonia.Controls;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Toast overlay: shows the items of a <see cref="INotificationCenter"/> (bound from MainViewModel
/// in MainView.axaml). The host is aligned to the top-right corner and sized to its content, so while
/// there are no notifications it takes no space and does not intercept taps on the page below.
/// Dismiss buttons call the item's <c>DismissCommand</c>, which removes it from the center.
/// </summary>
public partial class NotificationHost : UserControl
{
    public static readonly StyledProperty<INotificationCenter?> CenterProperty =
        AvaloniaProperty.Register<NotificationHost, INotificationCenter?>(nameof(Center));

    public NotificationHost()
    {
        InitializeComponent();
    }

    public INotificationCenter? Center
    {
        get => GetValue(CenterProperty);
        set => SetValue(CenterProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CenterProperty)
            Show(change.GetNewValue<INotificationCenter?>());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Show(Center);
    }

    private void Show(INotificationCenter? center) => Toasts.ItemsSource = center?.Items;
}