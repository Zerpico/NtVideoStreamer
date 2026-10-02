using System;

namespace Frontend.Navigation;

/// <summary>
/// UI-agnostic description of a navigable page. Views and icons are attached in the presentation layer.
/// Created by PageRegistrationBuilder: view models are created by <see cref="CreateViewModel"/>,
/// <see cref="ViewModelType"/> is only a lookup key.
/// </summary>
public sealed class PageDescriptor
{
    public required string Key { get; init; }

    public required string Title { get; init; }

    public required string Path { get; init; }

    public MenuPlacement Placement { get; init; }

    public PageScope Scope { get; init; }

    /// <summary>
    /// True: one view model per server (or per app for app pages), the page keeps its state between visits.
    /// False: a new view model on every visit, disposed when the page is left.
    /// </summary>
    public bool KeepAlive { get; init; }

    /// <summary>Menu item highlighted while this page is shown (the channel list for a channel page).</summary>
    public string? ParentKey { get; init; }

    public required Type ViewModelType { get; init; }

    /// <summary>Type of the navigation parameter; null for pages without one.</summary>
    public Type? ArgsType { get; init; }

    public bool HasArgs => ArgsType is not null;

    /// <summary>Creates (or resolves, for kept-alive pages) the view model from the server scope or the root container.</summary>
    public required Func<IServiceProvider, object> CreateViewModel { get; init; }

    /// <summary>Restores the parameter from the URL segment; set when <see cref="ArgsType"/> is set.</summary>
    public Func<string, IRouteArgs?>? ParseArgs { get; init; }
}
