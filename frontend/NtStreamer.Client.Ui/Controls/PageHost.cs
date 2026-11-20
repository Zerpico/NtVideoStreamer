using System.Collections.Generic;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Hosts the current page of <see cref="Navigation"/>. Visited page views stay in the visual tree and are only hidden:
/// re-attaching a view (as ContentControl does on every content change) re-applies styles and
/// re-runs layout of the whole page, which is noticeably slow in WASM.
/// One view per page view model instance is kept, so the same page of two servers has two views.
/// Views of closed pages (<see cref="INavigationService.PageClosed"/>) are released.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<INavigationService?> NavigationProperty =
        AvaloniaProperty.Register<PageHost, INavigationService?>(nameof(Navigation));

    private readonly Dictionary<IPage, Control> _views = new(ReferenceEqualityComparer.Instance);
    private INavigationService? _subscribed;
    private Control? _current;
    private bool _isAttached;

    public INavigationService? Navigation
    {
        get => GetValue(NavigationProperty);
        set => SetValue(NavigationProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == NavigationProperty && _isAttached)
            Subscribe(change.GetNewValue<INavigationService?>());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Subscribe(Navigation);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // The navigation outlives the view (e.g. a new Android activity creates a new main view).
        _isAttached = false;
        Subscribe(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Subscribe(INavigationService? navigation)
    {
        if (_subscribed == navigation)
            return;

        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= OnNavigationPropertyChanged;
            _subscribed.PageClosed -= OnPageClosed;
        }

        _subscribed = navigation;

        if (navigation is not null)
        {
            navigation.PropertyChanged += OnNavigationPropertyChanged;
            navigation.PageClosed += OnPageClosed;
        }

        Show(navigation?.CurrentPage);
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INavigationService.CurrentPage))
            Show(_subscribed?.CurrentPage);
    }

    private void OnPageClosed(object? sender, IPage page) => Release(page);

    /// <summary>Removes the view of a page that will not be shown again.</summary>
    private void Release(IPage page)
    {
        if (!_views.Remove(page, out var view))
            return;

        Children.Remove(view);
        view.DataContext = null;
        if (_current == view)
            _current = null;
    }

    private void Show(IPage? page)
    {
        if (_current is not null)
            _current.IsVisible = false;
        _current = null;

        if (page is null)
            return;

        if (!_views.TryGetValue(page, out var view))
        {
            view = this.FindDataTemplate(page)?.Build(page)
                   ?? new TextBlock { Text = $"No view for {page.GetType().Name}" };
            view.DataContext = page;
            _views[page] = view;
            Children.Add(view);
        }

        view.IsVisible = true;
        _current = view;
    }
}
