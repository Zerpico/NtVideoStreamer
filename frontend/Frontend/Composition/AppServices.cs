using Frontend.Navigation;
using Frontend.ViewModels;
using Frontend.Views.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Composition;

/// <summary>
/// Composition root of the shared app. Platform-specific services are added by the head projects
/// via <see cref="App.ConfigurePlatformServices"/>.
/// </summary>
public static class AppServices
{
    public static IServiceCollection AddFrontend(this IServiceCollection services)
    {
        services.AddNavigation();

        // Menu order follows registration order. Icons are assigned by key in MainView.axaml.
        services.AddPages(pages => pages
            .Add<DashboardViewModel, DashboardView>("dashboard", "Dashboard", path: "/")
            .Add<ChannelsViewModel, ChannelsView>("channels", "Channels")
            .Add<StorageViewModel, StorageView>("storage", "Storage")
            .Add<ServerMonitorViewModel, ServerMonitorView>("server-monitor", "Server Monitor")
            .Add<DiagnosticsViewModel, DiagnosticsView>("diagnostics", "Diagnostics")
            .Add<ServerConfigViewModel, ServerConfigView>("server-config", "Server Config", MenuPlacement.Footer));

        services.AddSingleton<MainViewModel>();

        return services;
    }
}
