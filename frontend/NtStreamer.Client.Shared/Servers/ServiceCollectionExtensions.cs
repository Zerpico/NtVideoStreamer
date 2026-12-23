using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Shared.ViewModels;

namespace NtStreamer.Client.Shared.Servers;

public static class ServiceCollectionExtensions
{
    /// <summary>Каталог серверов поверх хранилища, выбранного хостом, и ViewModel страниц.</summary>
    public static IServiceCollection AddServerCatalog(this IServiceCollection services, IServerStore store)
    {
        services.AddSingleton(store);
        services.AddSingleton<ServerCatalog>();
        services.AddSingleton<DeviceConnectivity>();
        services.AddViewModels();
        return services;
    }

    /// <summary>
    /// ViewModel - Transient: каждую создаёт DI-область своей страницы (<c>ViewBase</c>) и удаляет вместе с ней.
    /// </summary>
    private static void AddViewModels(this IServiceCollection services)
    {
        services.AddTransient<OverviewViewModel>();
        services.AddTransient<ChannelsViewModel>();
        services.AddTransient<ChannelViewModel>();
        services.AddTransient<ChannelEditorViewModel>();
        services.AddTransient<LibraryViewModel>();
        services.AddTransient<StatisticsViewModel>();
        services.AddTransient<SettingsViewModel>();
    }
}
