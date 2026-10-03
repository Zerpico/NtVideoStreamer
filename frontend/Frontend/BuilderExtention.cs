using System;
using System.Text.Json;
using Avalonia;
using Frontend.Navigation;
using Frontend.Presentation;
using Frontend.Presentation.Interaction;
using Frontend.Servers;
using Frontend.ViewModels;
using Frontend.ViewModels.Pages;
using Frontend.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NtStreamer.SDK.Serialization;

namespace Frontend;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddNavigation(this IServiceCollection services)
    {
        services.TryAddSingleton<IPageRegistry, PageRegistry>();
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

        return services;
    }

    /// <summary>UI services: page views, UI thread, interaction mode (pointer or touch).</summary>
    public static IServiceCollection AddPresentation(this IServiceCollection services)
    {
        services.TryAddSingleton<PageViewTemplate>();
        services.TryAddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        // Platforms without a hint (Linux desktop) start in the pointer mode; the input switches it to touch.
        services.TryAddSingleton<IInteractionHints>(new FixedInteractionHints(InteractionMode.Pointer));
        services.TryAddSingleton<InteractionModeService>();
        return services;
    }

    public static IServiceCollection AddPages(this IServiceCollection services, Action<PageRegistrationBuilder> configure)
    {
        configure(new PageRegistrationBuilder(services));
        return services;
    }

    /// <summary>
    /// Registers the services of a platform head project (navigation platform, server store, ...)
    /// in the app container, next to the shared services from <see cref="AppServices.AddFrontend"/>.
    /// </summary>
    public static AppBuilder UsePlatformServices(this AppBuilder builder, Action<IServiceCollection> configure) =>
        builder.AfterSetup(b => ((App)b.Instance!).ConfigurePlatformServices = configure);

    public static IServiceCollection AddFrontend(this IServiceCollection services)
    {
        services.AddNavigation();
        services.AddServers();
        services.AddPresentation();
        services.Configure<JsonSerializerOptions>(NtStreamerJsonOptions.Configure);

        // Menu order follows registration order. Icons are assigned by key in MainView.axaml.
        // Server or app page is decided by the view model base class, lifetime by keepAlive (see PageRegistrationBuilder).
        services.AddPages(pages => pages
            .AddPage<DashboardViewModel, DashboardView>(PageKeys.Dashboard, "Dashboard", path: "/")
            .AddPage<ChannelsViewModel, ChannelsView>(PageKeys.Channels, "Channels")
            .AddPageWithArgs<ChannelViewModel, ChannelView, ChannelArgs>(PageKeys.Channel, "Channel", path: "/channels", parent: PageKeys.Channels)
            .AddPage<StorageViewModel, StorageView>(PageKeys.Storage, "Storage")
            .AddPage<ServerMonitorViewModel, ServerMonitorView>(PageKeys.ServerMonitor, "Server Monitor")
            .AddPage<DiagnosticsViewModel, DiagnosticsView>(PageKeys.Diagnostics, "Diagnostics")
            .AddPage<ServerConfigViewModel, ServerConfigView>(PageKeys.ServerConfig, "Server Config", MenuPlacement.Footer)
            .AddPage<ServersViewModel, ServersView>(PageKeys.Servers, "Servers", MenuPlacement.Footer));

        services.AddSingleton<MainViewModel>();

        return services;
    }
}
