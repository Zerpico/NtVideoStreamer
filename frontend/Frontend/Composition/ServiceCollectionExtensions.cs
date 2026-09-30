using System;
using Frontend.Navigation;
using Frontend.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frontend.Composition;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Navigation infrastructure. A platform may register its own <see cref="INavigationPlatform"/> before this call.
    /// </summary>
    public static IServiceCollection AddNavigation(this IServiceCollection services)
    {
        services.TryAddSingleton<INavigationPlatform, DefaultNavigationPlatform>();
        services.TryAddSingleton<IPageRegistry, PageRegistry>();
        services.TryAddSingleton<INavigationService, NavigationService>();
        services.TryAddSingleton<PageViewTemplate>();
        return services;
    }

    public static IServiceCollection AddPages(this IServiceCollection services, Action<PageRegistrationBuilder> configure)
    {
        configure(new PageRegistrationBuilder(services));
        return services;
    }
}
