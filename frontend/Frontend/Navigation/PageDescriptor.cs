using System;

namespace Frontend.Navigation;

/// <summary>
/// UI-agnostic description of a navigable page. Views and icons are attached in the presentation layer.
/// Created by PageRegistrationBuilder; see <see cref="PageDescriptor{TViewModel}"/> and <see cref="PageDescriptor{TViewModel, TArgs}"/>.
/// </summary>
public abstract class PageDescriptor
{
    public required string Key { get; init; }

    public required string Title { get; init; }

    public required string Path { get; init; }

    public MenuPlacement Placement { get; init; }

    public PageScope Scope { get; init; }

    /// <summary>
    /// True: one view model per server (or per app for app pages), the page keeps its state between visits.
    /// False: a new view model on every visit, disposed when the page is left. Always false for pages with a parameter.
    /// </summary>
    public bool KeepAlive { get; init; }

    /// <summary>Menu item highlighted while this page is shown (the channel list for a channel page).</summary>
    public string? ParentKey { get; init; }

    /// <summary>Type of the page view model; only a lookup key, view models are created by <see cref="CreatePage"/>.</summary>
    public abstract Type ViewModelType { get; }

    /// <summary>Type of the navigation parameter; null for pages without one.</summary>
    public virtual Type? ArgsType => null;

    public bool HasArgs => ArgsType is not null;

    /// <summary>
    /// Creates (or, for kept-alive pages, resolves) the view model and passes it the parameter.
    /// <paramref name="services"/> is the server scope for server pages and the root container for app pages.
    /// </summary>
    public abstract IPage CreatePage(IServiceProvider services, IRouteArgs? args);

    /// <summary>Restores the parameter from the URL segment. Null if the segment is not valid or the page takes no parameter.</summary>
    public virtual IRouteArgs? ParseArgs(string route) => null;
}
