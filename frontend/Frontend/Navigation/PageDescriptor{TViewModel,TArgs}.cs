using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Navigation;

/// <summary>
/// Page with a parameter, e.g. a channel. A new view model is created on every navigation (not registered in DI)
/// and disposed by the navigation when the page is left.
/// </summary>
public sealed class PageDescriptor<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TViewModel, TArgs>
    : PageDescriptor
    where TViewModel : class, IRoutePage<TArgs>
    where TArgs : class, IRouteArgs<TArgs>
{
    public override Type ViewModelType => typeof(TViewModel);

    public override Type ArgsType => typeof(TArgs);

    public override IPage CreatePage(IServiceProvider services, IRouteArgs? args)
    {
        if (args is not TArgs pageArgs)
            throw new ArgumentException($"Page '{Key}' takes {typeof(TArgs).Name}, not {args?.GetType().Name ?? "null"}.", nameof(args));

        var page = ActivatorUtilities.CreateInstance<TViewModel>(services);
        page.SetArgs(pageArgs);
        return page;
    }

    public override IRouteArgs? ParseArgs(string route) => TArgs.FromRoute(route);
}
