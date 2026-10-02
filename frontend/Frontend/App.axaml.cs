using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Frontend.Composition;
using Frontend.Navigation;
using Frontend.Presentation;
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
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            ApplyTouchResources();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = BuildServices();

        DataTemplates.Add(Services.GetRequiredService<PageViewTemplate>());
        Services.GetRequiredService<INavigationService>().Start();

        var mainViewModel = Services.GetRequiredService<MainViewModel>();

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new MainWindow { DataContext = mainViewModel };
                break;
            case IActivityApplicationLifetime activity:
                activity.MainViewFactory = () => new MainWindow { DataContext = mainViewModel };
                break;
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = new MainView { DataContext = mainViewModel };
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
            // Catches a singleton that depends on a server-scoped service.
            ValidateScopes = true,
#endif
        });
    }

    /// <summary>
    /// Bigger navigation elements on phones. These FluentAvalonia resources are referenced as
    /// StaticResource in its templates, so they must be set before any view is created.
    /// </summary>
    private void ApplyTouchResources()
    {
        Resources["PaneToggleButtonHeight"] = 48d;
        Resources["PaneToggleButtonWidth"] = 48d;
        Resources["PaneToggleButtonHeightGridLength"] = new GridLength(48);
        Resources["NavigationViewItemOnLeftMinHeight"] = 48d;
    }
}
