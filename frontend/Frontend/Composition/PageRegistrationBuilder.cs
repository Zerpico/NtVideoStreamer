using System;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Frontend.Navigation;
using Frontend.Presentation;
using Frontend.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Composition;

/// <summary>
/// Registers pages. View models and views are created by delegates captured here with the generic types,
/// so nothing is created by <see cref="Type"/> later (safe for trimming and AOT).
/// </summary>
/// <remarks>
/// Common parameters:
/// <list type="bullet">
/// <item><c>key</c>: unique page key. Also used to pick the menu icon in XAML (see MainView.axaml).</item>
/// <item><c>title</c>: title shown in the menu and in the page header (a view model may override it, see <see cref="IPageTitle"/>).</item>
/// <item><c>placement</c>: where the page is shown in the menu.</item>
/// <item><c>path</c>: URL path of the page; defaults to "/{key}".</item>
/// <item>
/// <c>keepAlive</c>: true keeps the page state between visits, one view model per server (server pages)
/// or per app (app pages). False recreates the view model on every visit and disposes it when the page is left.
/// </item>
/// </list>
/// </remarks>
public sealed class PageRegistrationBuilder(IServiceCollection services)
{
    /// <summary>Page that shows data of the selected server.</summary>
    public PageRegistrationBuilder AddServerPage<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        TView>(
        string key,
        string title,
        MenuPlacement placement = MenuPlacement.Main,
        string? path = null,
        bool keepAlive = true)
        where TViewModel : ServerPageViewModel
        where TView : Control, new() =>
        AddPage<TViewModel, TView>(key, title, placement, path, PageScope.Server, keepAlive);

    /// <summary>
    /// Server page opened with a parameter, e.g. a channel: <c>/channels/42</c>. Not shown in the menu;
    /// a new view model is created on every navigation and disposed when the page is left.
    /// </summary>
    /// <param name="parent">Key of the menu item highlighted while this page is shown (e.g. the channel list).</param>
    public PageRegistrationBuilder AddServerPage<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        TView,
        TArgs>(
        string key,
        string title,
        string? path = null,
        string? parent = null)
        where TViewModel : ServerPageViewModel<TArgs>
        where TView : Control, new()
        where TArgs : class, IRouteArgs<TArgs> =>
        AddPage<TViewModel, TView, TArgs>(key, title, path, parent, PageScope.Server);

    /// <summary>Page that does not depend on a server (server list, app settings).</summary>
    public PageRegistrationBuilder AddAppPage<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        TView>(
        string key,
        string title,
        MenuPlacement placement = MenuPlacement.Main,
        string? path = null,
        bool keepAlive = true)
        where TViewModel : PageViewModel
        where TView : Control, new() =>
        AddPage<TViewModel, TView>(key, title, placement, path, PageScope.App, keepAlive);

    /// <summary>App page opened with a parameter. See the server page overload.</summary>
    public PageRegistrationBuilder AddAppPage<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        TView,
        TArgs>(
        string key,
        string title,
        string? path = null,
        string? parent = null)
        where TViewModel : PageViewModel<TArgs>
        where TView : Control, new()
        where TArgs : class, IRouteArgs<TArgs> =>
        AddPage<TViewModel, TView, TArgs>(key, title, path, parent, PageScope.App);

    private PageRegistrationBuilder AddPage<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        TView>(
        string key,
        string title,
        MenuPlacement placement,
        string? path,
        PageScope scope,
        bool keepAlive)
        where TViewModel : PageViewModel
        where TView : Control, new()
    {
        Func<IServiceProvider, object> create;
        if (keepAlive)
        {
            if (scope == PageScope.Server)
                services.AddScoped<TViewModel>();
            else
                services.AddSingleton<TViewModel>();
            create = provider => provider.GetRequiredService<TViewModel>();
        }
        else
        {
            // Not registered in the container, so that it does not hold disposable instances until the scope ends.
            create = provider => ActivatorUtilities.CreateInstance<TViewModel>(provider);
        }

        return Add<TViewModel, TView>(new PageDescriptor
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path ?? "/" + key),
            Placement = placement,
            Scope = scope,
            KeepAlive = keepAlive,
            ViewModelType = typeof(TViewModel),
            CreateViewModel = create,
        });
    }

    private PageRegistrationBuilder AddPage<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel,
        TView,
        TArgs>(
        string key,
        string title,
        string? path,
        string? parent,
        PageScope scope)
        where TViewModel : PageViewModel, IRoutePage<TArgs>
        where TView : Control, new()
        where TArgs : class, IRouteArgs<TArgs> =>
        Add<TViewModel, TView>(new PageDescriptor
        {
            Key = key,
            Title = title,
            Path = RoutePath.Normalize(path ?? "/" + key),
            Placement = MenuPlacement.Hidden,
            Scope = scope,
            KeepAlive = false,
            ParentKey = parent,
            ViewModelType = typeof(TViewModel),
            ArgsType = typeof(TArgs),
            CreateViewModel = provider => ActivatorUtilities.CreateInstance<TViewModel>(provider),
            ParseArgs = TArgs.FromRoute,
        });

    private PageRegistrationBuilder Add<TViewModel, TView>(PageDescriptor page)
        where TView : Control, new()
    {
        services.AddSingleton(page);
        services.AddSingleton(new PageViewFactory(typeof(TViewModel), static () => new TView()));
        return this;
    }
}
