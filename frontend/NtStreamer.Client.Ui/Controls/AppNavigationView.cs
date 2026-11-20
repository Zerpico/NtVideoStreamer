using System;
using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Input;
using Avalonia.Interactivity;
using FluentAvalonia.UI.Controls;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Navigation view of the app shell: the FluentAvalonia NavigationView connected to <see cref="INavigationService"/>.
/// <list type="bullet">
/// <item>menu clicks go to <see cref="ItemInvokedCommand"/> (also a click on the already highlighted item);</item>
/// <item>system back (Android button, Alt+Left, mouse back button) closes the pane opened over the content, then goes back;
/// forward (Alt+Right, mouse forward button) goes forward. In the browser both are left to the browser history;</item>
/// <item>in the phone layout the pane is opened and closed by an edge swipe and closed after each navigation;</item>
/// <item>the <c>:overlay</c> pseudo-class is set while the pane is open over the content (dims it, see AppStyles.axaml).</item>
/// </list>
/// </summary>
[PseudoClasses(OverlayPseudoClass)]
public class AppNavigationView : FANavigationView
{
    public static readonly StyledProperty<INavigationService?> NavigationProperty =
        AvaloniaProperty.Register<AppNavigationView, INavigationService?>(nameof(Navigation));

    public static readonly StyledProperty<ICommand?> ItemInvokedCommandProperty =
        AvaloniaProperty.Register<AppNavigationView, ICommand?>(nameof(ItemInvokedCommand));

    public static readonly StyledProperty<ShellOverlayState?> ShellOverlayStateProperty =
        AvaloniaProperty.Register<AppNavigationView, ShellOverlayState?>(nameof(ShellOverlayState));

    private const string OverlayPseudoClass = ":overlay";
    private const double SwipeDistance = 60;
    private const double EdgeSwipeZone = 24;

    private INavigationService? _subscribed;
    private TopLevel? _topLevel;
    private Point? _swipeStart;
    private bool _swipeStartedWithPaneOpen;

    public AppNavigationView()
    {
        DisplayModeChanged += (_, _) =>
        {
            UpdateOverlay(IsPaneOpen);
            ShellOverlayState?.SetNavigationMinimal(IsMinimalMode);
        };
        PaneOpening += (_, _) => UpdateOverlay(isPaneOpen: true);
        PaneClosing += (_, _) => UpdateOverlay(isPaneOpen: false);
        ItemInvoked += OnItemInvoked;

        AddHandler(PointerPressedEvent, OnSwipePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnSwipePointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnPointerPressedForward, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKeyDownForward, RoutingStrategies.Tunnel);
    }

    /// <summary>Navigation that handles back/forward requests and whose page changes close the overlay pane.</summary>
    public INavigationService? Navigation
    {
        get => GetValue(NavigationProperty);
        set => SetValue(NavigationProperty, value);
    }

    /// <summary>Executed with the data item of the invoked menu item.</summary>
    public ICommand? ItemInvokedCommand
    {
        get => GetValue(ItemInvokedCommandProperty);
        set => SetValue(ItemInvokedCommandProperty, value);
    }

    /// <summary>Shell state the view reports the overlay pane to and consults for back handling.</summary>
    public ShellOverlayState? ShellOverlayState
    {
        get => GetValue(ShellOverlayStateProperty);
        set => SetValue(ShellOverlayStateProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(FANavigationView);

    private bool IsMinimalMode => DisplayMode == FANavigationViewDisplayMode.Minimal;

    private bool UsesPlatformHistory => Navigation?.IsHistoryManagedByPlatform ?? false;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == NavigationProperty && _topLevel is not null)
            Subscribe(change.GetNewValue<INavigationService?>());
        else if (change.Property == ShellOverlayStateProperty)
        {
            UpdateOverlay(IsPaneOpen);
            ShellOverlayState?.SetNavigationMinimal(IsMinimalMode);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null)
            _topLevel.BackRequested += OnBackRequested;

        Subscribe(Navigation);
        UpdateOverlay(IsPaneOpen);
        ShellOverlayState?.SetNavigationMinimal(IsMinimalMode);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null)
            _topLevel.BackRequested -= OnBackRequested;
        _topLevel = null;

        // The navigation outlives the view (e.g. a new Android activity creates a new main view).
        Subscribe(null);

        base.OnDetachedFromVisualTree(e);
    }

    private void Subscribe(INavigationService? navigation)
    {
        if (_subscribed == navigation)
            return;

        if (_subscribed is not null)
            _subscribed.PropertyChanged -= OnNavigationPropertyChanged;

        _subscribed = navigation;

        if (navigation is not null)
            navigation.PropertyChanged += OnNavigationPropertyChanged;
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Covers navigation that did not come from a menu click (back button, browser history, links in pages).
        if (e.PropertyName == nameof(INavigationService.CurrentDescriptor) && IsMinimalMode)
            IsPaneOpen = false;
    }

    private void OnItemInvoked(object? sender, FANavigationViewItemInvokedEventArgs e)
    {
        if (e.InvokedItemContainer?.DataContext is { } item && ItemInvokedCommand is { } command && command.CanExecute(item))
            command.Execute(item);
    }

    private void UpdateOverlay(bool isPaneOpen)
    {
        var overlay = isPaneOpen && IsMinimalMode;
        PseudoClasses.Set(OverlayPseudoClass, overlay);
        ShellOverlayState?.SetNavigationPaneOpen(overlay);
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        // In the browser the history is owned by the browser itself (see BrowserNavigationPlatform).
        if (Navigation is not { } navigation || e.Handled || UsesPlatformHistory)
            return;

        if (IsMinimalMode && IsPaneOpen)
        {
            IsPaneOpen = false;
            e.Handled = true;
        }
        else if (ShellOverlayState?.HandleBackRequest() == true)
        {
            // A fullscreen player consumed the request (exits fullscreen instead of navigating back).
            e.Handled = true;
        }
        else
        {
            e.Handled = navigation.HandleBackRequest();
        }
    }

    private void OnKeyDownForward(object? sender, KeyEventArgs e)
    {
        var isForward = e.Key == Key.BrowserForward ||
                        (e.Key == Key.Right && e.KeyModifiers == KeyModifiers.Alt);

        if (isForward && Navigation?.HandleForwardRequest() == true)
            e.Handled = true;
    }

    private void OnPointerPressedForward(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsXButton2Pressed && Navigation?.HandleForwardRequest() == true)
            e.Handled = true;
    }

    private void OnSwipePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsMinimalMode || e.Pointer.Type == PointerType.Mouse)
        {
            _swipeStart = null;
            return;
        }

        _swipeStart = e.GetPosition(this);
        _swipeStartedWithPaneOpen = IsPaneOpen;

        // Без захвата отпускание указателя вне контрола не придёт и жест «зависнет».
        e.Pointer.Capture(this);
    }

    private void OnSwipePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Отпускаем только захват самого свайпа. Безусловный Capture(null) здесь выполняется
        // в tunnel-фазе до Button и отбирает его capture — тогда Click не срабатывает.
        if (_swipeStart is not null)
            e.Pointer.Capture(null);

        if (_swipeStart is not { } start || !IsMinimalMode)
            return;
        _swipeStart = null;

        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SwipeDistance || Math.Abs(delta.X) < Math.Abs(delta.Y) * 1.5)
            return;

        if (_swipeStartedWithPaneOpen && delta.X < 0)
        {
            IsPaneOpen = false;
        }
        else if (!_swipeStartedWithPaneOpen && delta.X > 0 && start.X <= EdgeSwipeZone)
        {
            IsPaneOpen = true;
        }
    }
}
