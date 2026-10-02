using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using FluentAvalonia.UI.Controls;
using Frontend.Navigation;
using Frontend.ViewModels;

namespace Frontend.Views;

public partial class MainView : UserControl
{
    private const double SwipeDistance = 60;
    private const double EdgeSwipeZone = 24;

    private TopLevel? _topLevel;
    private MainViewModel? _viewModel;
    private Point? _swipeStart;
    private bool _swipeStartedWithPaneOpen;

    public MainView()
    {
        InitializeComponent();

        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            NavView.PaneDisplayMode = FANavigationViewPaneDisplayMode.LeftMinimal;

        NavView.DisplayModeChanged += (_, e) => UpdateFormFactor(e.DisplayMode);
        NavView.PaneOpening += (_, _) => UpdateScrim(isPaneOpen: true);
        NavView.PaneClosing += (_, _) => UpdateScrim(isPaneOpen: false);
        NavView.ItemInvoked += (_, e) =>
        {
            if (e.InvokedItemContainer?.DataContext is PageDescriptor page)
                _viewModel?.OnMenuItemInvoked(page);
        };

        NavView.AddHandler(PointerPressedEvent, OnSwipePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        NavView.AddHandler(PointerReleasedEvent, OnSwipePointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);

        AddHandler(KeyDownEvent, OnKeyDownForward, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPointerPressedForward, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private bool IsMinimalMode => NavView.DisplayMode == FANavigationViewDisplayMode.Minimal;

    private bool UsesPlatformHistory => _viewModel?.Navigation.IsHistoryManagedByPlatform ?? false;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.Navigation.PropertyChanged -= OnNavigationPropertyChanged;
            _viewModel.Navigation.PageClosed -= OnPageClosed;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null)
        {
            _viewModel.Navigation.PropertyChanged += OnNavigationPropertyChanged;
            _viewModel.Navigation.PageClosed += OnPageClosed;
        }
    }

    private void OnPageClosed(object? sender, object page) => Pages.Release(page);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null)
            _topLevel.BackRequested += OnBackRequested;

        UpdateFormFactor(NavView.DisplayMode);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null)
            _topLevel.BackRequested -= OnBackRequested;
        _topLevel = null;

        base.OnDetachedFromVisualTree(e);
    }

    private void UpdateFormFactor(FANavigationViewDisplayMode mode)
    {
        var isMobile = mode == FANavigationViewDisplayMode.Minimal;
        Classes.Set("mobile", isMobile);

        // NavigationViewItemOnLeftMinHeight is a DynamicResource in FluentAvalonia templates,
        // so it can be switched at runtime (e.g. when the browser window gets narrow).
        if (isMobile)
            Resources["NavigationViewItemOnLeftMinHeight"] = 48d;
        else
            Resources.Remove("NavigationViewItemOnLeftMinHeight");

        UpdateScrim(NavView.IsPaneOpen);
    }

    private void UpdateScrim(bool isPaneOpen) =>
        Scrim.Opacity = isPaneOpen && IsMinimalMode ? 1 : 0;

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Covers navigation that did not come from a menu click (back button, browser history).
        if (e.PropertyName == nameof(INavigationService.CurrentDescriptor) && IsMinimalMode)
            NavView.IsPaneOpen = false;
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null || e.Handled)
            return;

        // In the browser the history is owned by the browser itself (see BrowserNavigationPlatform).
        if (UsesPlatformHistory)
            return;

        if (IsMinimalMode && NavView.IsPaneOpen)
        {
            NavView.IsPaneOpen = false;
            e.Handled = true;
        }
        else
        {
            e.Handled = _viewModel.Navigation.HandleBackRequest();
        }
    }

    private void OnKeyDownForward(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null)
            return;

        var isForward = e.Key == Key.BrowserForward ||
                        (e.Key == Key.Right && e.KeyModifiers == KeyModifiers.Alt);

        if (isForward && _viewModel.Navigation.HandleForwardRequest())
            e.Handled = true;
    }

    private void OnPointerPressedForward(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel is null)
            return;

        if (e.GetCurrentPoint(this).Properties.IsXButton2Pressed && _viewModel.Navigation.HandleForwardRequest())
            e.Handled = true;
    }

    private void OnSwipePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsMinimalMode || e.Pointer.Type == PointerType.Mouse)
        {
            _swipeStart = null;
            return;
        }

        _swipeStart = e.GetPosition(NavView);
        _swipeStartedWithPaneOpen = NavView.IsPaneOpen;
    }

    private void OnSwipePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_swipeStart is not { } start || !IsMinimalMode)
            return;
        _swipeStart = null;

        var delta = e.GetPosition(NavView) - start;
        if (Math.Abs(delta.X) < SwipeDistance || Math.Abs(delta.X) < Math.Abs(delta.Y) * 1.5)
            return;

        if (_swipeStartedWithPaneOpen && delta.X < 0)
        {
            NavView.IsPaneOpen = false;
        }
        else if (!_swipeStartedWithPaneOpen && delta.X > 0 && start.X <= EdgeSwipeZone)
        {
            NavView.IsPaneOpen = true;
        }
    }
}
