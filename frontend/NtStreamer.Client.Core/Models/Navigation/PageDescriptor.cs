using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Core.Models.Navigation;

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
    /// True: the page cannot be shown without a parameter (a classic parameter page, always re-created).
    /// False: the page is reachable without one - a page that takes no parameter, or a master page whose
    /// parameter is optional (<see cref="IReroutablePage"/>).
    /// </summary>
    public virtual bool RequiresArgs => false;

    /// <summary>
    /// Creates (or, for kept-alive pages, resolves) the view model and passes it the parameter.
    /// <paramref name="services"/> is the server scope for server pages and the root container for app pages.
    /// </summary>
    public abstract IPage CreatePage(IServiceProvider services, IRouteArgs? args);

    /// <summary>Restores the parameter from the URL segment. Null if the segment is not valid or the page takes no parameter.</summary>
    public virtual IRouteArgs? ParseArgs(string route)
    {
        return null;
    }
}

/// <summary>
/// Page with a parameter, e.g. a channel. A new view model is created on every navigation (not registered in DI)
/// and disposed by the navigation when the page is left.
/// </summary>
public sealed class PageDescriptor<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel, TArgs>
    : PageDescriptor
    where TViewModel : class, IPage
    where TArgs : class, IRouteArgs<TArgs>
{
    public override Type ViewModelType => typeof(TViewModel);

    public override Type ArgsType => typeof(TArgs);

    public override bool RequiresArgs => true;

    // The parameter reaches the page through PageContext (see NavigationService.CreatePage), not here.
    public override IPage CreatePage(IServiceProvider services, IRouteArgs? args)
    {
        if (args is not TArgs)
        {
            throw new ArgumentException(
                $"Page '{Key}' takes {typeof(TArgs).Name}, not {args?.GetType().Name ?? "null"}.", nameof(args));
        }

        return ActivatorUtilities.CreateInstance<TViewModel>(services);
    }

    public override IRouteArgs? ParseArgs(string route)
    {
        return TArgs.FromRoute(route);
    }
}

/// <summary>Page without a parameter (menu items).</summary>
public sealed class PageDescriptor<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel>
    : PageDescriptor
    where TViewModel : class, IPage
{
    public override Type ViewModelType => typeof(TViewModel);

    // Kept-alive view models are registered in DI by PageRegistrationBuilder (Scoped or Singleton), the container owns them.
    // The others are not registered, so that the container does not hold disposable instances until its scope ends;
    // the navigation disposes them when the page is left.
    public override IPage CreatePage(IServiceProvider services, IRouteArgs? args)
    {
        return KeepAlive
            ? services.GetRequiredService<TViewModel>()
            : ActivatorUtilities.CreateInstance<TViewModel>(services);
    }
}

/// <summary>
/// Master page with an optional parameter (the channel list: "/channels" with no selection, "/channels/42"
/// with one). Kept alive like a parameterless page; the navigation changes the parameter in place via
/// <see cref="IReroutablePage.OnRouteChanged"/> instead of re-creating the view model.
/// </summary>
public sealed class MasterPageDescriptor<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel, TArgs>
    : PageDescriptor
    where TViewModel : class, IReroutablePage
    where TArgs : class, IRouteArgs<TArgs>
{
    public override Type ViewModelType => typeof(TViewModel);

    public override Type ArgsType => typeof(TArgs);

    // Optional parameter: reachable both with and without one.
    public override bool RequiresArgs => false;

    public override IPage CreatePage(IServiceProvider services, IRouteArgs? args)
    {
        // Kept alive: one instance per server scope, owned by the container (like other keep-alive pages).
        TViewModel page = services.GetRequiredService<TViewModel>();
        page.OnRouteChanged(args);
        return page;
    }

    public override IRouteArgs? ParseArgs(string route)
    {
        return TArgs.FromRoute(route);
    }
}
