using System;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NtStreamer.Client.Core;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Navigation;
using NtStreamer.Client.Ui.ViewModels;
using NtStreamer.Client.Ui.ViewModels.Pages;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Models;
using NtStreamer.Client.Ui.Services;
using NtStreamer.Client.Ui.Templates;
using NtStreamer.Client.Ui.Views.Pages;

namespace NtStreamer.Client.Ui;

/// <summary>
/// Composition root of the client. Each head project adds its platform services
/// (<see cref="INavigationPlatform"/>, <see cref="IServerStore"/>, <see cref="IInteractionHints"/>)
/// via <see cref="UsePlatformServices"/>.
/// </summary>
public static class ClientBuilderExtensions
{
    /// <summary>
    /// Registers the services of a platform head project (navigation platform, server store, ...)
    /// in the app container, next to the shared services from <see cref="AddClient"/>.
    /// </summary>
    public static AppBuilder UsePlatformServices(this AppBuilder builder, Action<IServiceCollection> configure) =>
        // Runs after the App instance is created and before OnFrameworkInitializationCompleted builds the container.
        builder.AfterSetup(b => ((App)b.Instance!).ConfigurePlatformServices = configure);

    public static IServiceCollection AddClient(this IServiceCollection services)
    {
        services.AddClientCore();
        services.AddUiServices();

        // Menu order follows registration order. Icons are assigned by key in MainView.axaml.
        // Server or app page is decided by the view model base class, lifetime by keepAlive (see PageRegistrationBuilder).
        services.AddPages(pages => pages
            .AddPage<DashboardViewModel, DashboardView>(DashboardViewModel.PageKey, "Dashboard", path: "/")
            .AddPage<ChannelsViewModel, ChannelsView>(ChannelsViewModel.PageKey, "Channels")
            .AddPageWithArgs<ChannelViewModel, ChannelView, ChannelArgs>(ChannelViewModel.PageKey, "Channel", path: "/channels", parent: ChannelsViewModel.PageKey)
            .AddPage<StorageViewModel, StorageView>(StorageViewModel.PageKey, "Storage")
            .AddPage<ServerMonitorViewModel, ServerMonitorView>(ServerMonitorViewModel.PageKey, "Server Monitor")
            .AddPage<DiagnosticsViewModel, DiagnosticsView>(DiagnosticsViewModel.PageKey, "Diagnostics")
            .AddPage<ServerConfigViewModel, ServerConfigView>(ServerConfigViewModel.PageKey, "Server Config", MenuPlacement.Footer)
            .AddPage<ServersViewModel, ServersView>(ServersViewModel.PageKey, "Servers", MenuPlacement.Footer));

        services.AddSingleton<MainViewModel>();

        return services;
    }

    /// <summary>UI services: page views, UI thread, interaction mode (pointer or touch).</summary>
    public static IServiceCollection AddUiServices(this IServiceCollection services)
    {
        services.TryAddSingleton<PageViewTemplate>();
        services.TryAddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.TryAddSingleton<RootProvider>();
        services.TryAddSingleton<IFilePicker, AvaloniaFilePicker>();
        services.TryAddSingleton<IDialogService, AvaloniaDialogService>();
        // No-op player for platforms without one (Desktop, iOS); heads with a real player register theirs first.
        services.TryAddSingleton<IPlayerFactory, StubPlayerFactory>();
        // Platforms without a hint (Linux desktop) start in the pointer mode; the input switches it to touch.
        services.TryAddSingleton<IInteractionHints>(new FixedInteractionHints(InteractionMode.Pointer));
        services.TryAddSingleton<InteractionModeService>();
        // Shared state for overlays above the Avalonia content (native video): pane visibility and back handling.
        services.TryAddSingleton<ShellOverlayState>();
        return services;
    }

    public static IServiceCollection AddPages(this IServiceCollection services, Action<PageRegistrationBuilder> configure)
    {
        configure(new PageRegistrationBuilder(services));
        return services;
    }
}
