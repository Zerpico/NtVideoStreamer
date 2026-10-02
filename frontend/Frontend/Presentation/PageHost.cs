using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Frontend.Navigation;

namespace Frontend.Presentation;

/// <summary>
/// Hosts the current page. Visited page views stay in the visual tree and are only hidden:
/// re-attaching a view (as ContentControl does on every content change) re-applies styles and
/// re-runs layout of the whole page, which is noticeably slow in WASM.
/// One view per page view model instance is kept, so the same page of two servers has two views.
/// Views of closed pages must be released with <see cref="Release"/>.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<IPage?> PageProperty =
        AvaloniaProperty.Register<PageHost, IPage?>(nameof(Page));

    private readonly Dictionary<IPage, Control> _views = new(ReferenceEqualityComparer.Instance);
    private Control? _current;

    public IPage? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    /// <summary>Removes the view of a page that will not be shown again.</summary>
    public void Release(IPage page)
    {
        if (!_views.Remove(page, out var view))
            return;

        Children.Remove(view);
        view.DataContext = null;
        if (_current == view)
            _current = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PageProperty)
            Show(change.GetNewValue<IPage?>());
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
