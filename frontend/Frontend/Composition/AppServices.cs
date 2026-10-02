using Frontend.Navigation;
using Frontend.ViewModels;
using Frontend.ViewModels.Pages;
using Frontend.Views.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Composition;

/// <summary>
/// Composition root of the shared app. Each head project adds its platform services
/// (<see cref="INavigationPlatform"/>, <see cref="Servers.IServerStore"/>) via <see cref="AppBuilderExtensions.UsePlatformServices"/>.
/// </summary>
public static class AppServices
{
    public static IServiceCollection AddFrontend(this IServiceCollection services)
    {
        services.AddNavigation();
        services.AddServers();

        // Menu order follows registration order. Icons are assigned by key in MainView.axaml.
        // Server pages: each server gets its own view model instances.
        services.AddPages(pages => pages
            .AddServerPage<DashboardViewModel, DashboardView>("dashboard", "Dashboard", path: "/")
            .AddServerPage<ChannelsViewModel, ChannelsView>("channels", "Channels")
            .AddServerPage<ChannelViewModel, ChannelView, ChannelArgs>("channel", "Channel", path: "/channels", parent: "channels")
            .AddServerPage<StorageViewModel, StorageView>("storage", "Storage")
            .AddServerPage<ServerMonitorViewModel, ServerMonitorView>("server-monitor", "Server Monitor")
            .AddServerPage<DiagnosticsViewModel, DiagnosticsView>("diagnostics", "Diagnostics")
            .AddServerPage<ServerConfigViewModel, ServerConfigView>("server-config", "Server Config", MenuPlacement.Footer)
            .AddAppPage<ServersViewModel, ServersView>("servers", "Servers", MenuPlacement.Footer));

        services.AddSingleton<MainViewModel>();

        return services;
    }
}
