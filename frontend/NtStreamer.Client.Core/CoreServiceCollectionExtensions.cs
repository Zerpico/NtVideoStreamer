using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Services;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.Client.Core;

/// <summary>
/// UI-independent services of the client. The UI registers pages, view models and <see cref="IUiDispatcher"/>;
/// the head projects register <see cref="INavigationPlatform"/> and <see cref="IServerStore"/>.
/// </summary>
public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddClientCore(this IServiceCollection services)
    {
        services.AddNavigation();
        services.AddServers();
        services.TryAddSingleton<INotificationCenter, NotificationCenter>();
        services.TryAddSingleton<ISourceTypeCatalog, SourceTypeCatalog>();
        return services;
    }

    public static IServiceCollection AddNavigation(this IServiceCollection services)
    {
        services.TryAddSingleton<PageRegistry>();
        services.TryAddSingleton<INavigationService, NavigationService>();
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
        services.Configure<JsonSerializerOptions>(NtStreamerJsonOptions.Configure);
        return services;
    }
}
