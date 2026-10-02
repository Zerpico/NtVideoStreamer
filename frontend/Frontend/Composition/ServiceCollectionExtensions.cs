using System;
using Frontend.Navigation;
using Frontend.Presentation;
using Frontend.Servers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frontend.Composition;

/// <summary>Shared infrastructure. Platform services (<see cref="INavigationPlatform"/>, <see cref="IServerStore"/>) are registered by the head projects.</summary>
internal static class ServiceCollectionExtensions
{
    public static IServiceCollection AddNavigation(this IServiceCollection services)
    {
        services.TryAddSingleton<IPageRegistry, PageRegistry>();
        services.TryAddSingleton<INavigationService, NavigationService>();
        services.TryAddSingleton<PageViewTemplate>();
        return services;
    }

    /// <summary>
    /// Server list and per-server DI scopes.
    /// Server-specific services (API client, ...) should be registered as Scoped and may take <see cref="ServerContext"/>.
    /// </summary>
    public static IServiceCollection AddServers(this IServiceCollection services)
    {
        services.TryAddSingleton<IServerRegistry, ServerRegistry>();
        services.TryAddScoped<ServerContext>();
        services.TryAddScoped<ServerApi>();
        return services;
    }

    public static IServiceCollection AddPages(this IServiceCollection services, Action<PageRegistrationBuilder> configure)
    {
        configure(new PageRegistrationBuilder(services));
        return services;
    }
}
