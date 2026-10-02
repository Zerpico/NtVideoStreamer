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
        // Server or app page is decided by the view model base class, lifetime by keepAlive (see PageRegistrationBuilder).
        services.AddPages(pages => pages
            .AddPage<DashboardViewModel, DashboardView>("dashboard", "Dashboard", path: "/")
            .AddPage<ChannelsViewModel, ChannelsView>("channels", "Channels")
            .AddPageWithArgs<ChannelViewModel, ChannelView, ChannelArgs>("channel", "Channel", path: "/channels", parent: "channels")
            .AddPage<StorageViewModel, StorageView>("storage", "Storage")
            .AddPage<ServerMonitorViewModel, ServerMonitorView>("server-monitor", "Server Monitor")
            .AddPage<DiagnosticsViewModel, DiagnosticsView>("diagnostics", "Diagnostics")
            .AddPage<ServerConfigViewModel, ServerConfigView>("server-config", "Server Config", MenuPlacement.Footer)
            .AddPage<ServersViewModel, ServersView>("servers", "Servers", MenuPlacement.Footer));

        services.AddSingleton<MainViewModel>();

        return services;
    }
}
