using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Frontend.Navigation;
using Frontend.Presentation;
using Frontend.Presentation.Interaction;
using Frontend.ViewModels;
using Frontend.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend;

public partial class App : Application
{
    /// <summary>Platform services of the head project; set by <see cref="AppBuilderExtensions.UsePlatformServices"/>.</summary>
    internal Action<IServiceCollection>? ConfigurePlatformServices { get; set; }

    public IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        // Developer tools add noticeable overhead in WASM and are not usable there anyway.
        if (!OperatingSystem.IsBrowser())
            this.AttachDeveloperTools();
#endif
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = BuildServices();

        DataTemplates.Add(Services.GetRequiredService<PageViewTemplate>());

        // Touch resources are partly used as StaticResource by FluentAvalonia: applied before any view is created.
        var interaction = Services.GetRequiredService<InteractionModeService>();
        interaction.Initialize(this);

        Services.GetRequiredService<INavigationService>().Start();

        var mainViewModel = Services.GetRequiredService<MainViewModel>();

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = interaction.Track(new MainWindow { DataContext = mainViewModel });
                break;
            case IActivityApplicationLifetime activity:
                // Android may create several activities during the app lifetime, each with its own view.
                activity.MainViewFactory = () => interaction.Track(new MainView { DataContext = mainViewModel });
                break;
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = interaction.Track(new MainView { DataContext = mainViewModel });
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private IServiceProvider BuildServices()
    {
        if (ConfigurePlatformServices is null)
            throw new InvalidOperationException("Platform services are not registered. Call AppBuilder.UsePlatformServices(...) in the head project.");

        var services = new ServiceCollection();
        ConfigurePlatformServices(services);
        services.AddFrontend();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
#if DEBUG
            // Catches a singleton that depends on a server-scoped service and registrations that cannot be resolved.
            ValidateScopes = true,
            ValidateOnBuild = true,
#endif
        });
    }
}
