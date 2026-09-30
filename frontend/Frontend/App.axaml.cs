using System;
using Avalonia;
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
    /// <summary>
    /// Set by a platform head project (Browser, Android, ...) before the app starts to register
    /// platform-specific services, e.g. its own <see cref="INavigationPlatform"/>.
    /// </summary>
    public static Action<IServiceCollection>? ConfigurePlatformServices { get; set; }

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
        var services = new ServiceCollection();
        ConfigurePlatformServices?.Invoke(services);
        services.AddFrontend();
        Services = services.BuildServiceProvider();

        DataTemplates.Add(Services.GetRequiredService<PageViewTemplate>());
        Services.GetRequiredService<INavigationService>().Start();

        var mainViewModel = Services.GetRequiredService<MainViewModel>();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = mainViewModel
            };
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            singleViewFactoryApplicationLifetime.MainViewFactory = () => new MainView { DataContext = mainViewModel };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = new MainView
            {
                DataContext = mainViewModel
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Bigger navigation elements on phones. These FluentAvalonia resources are referenced as
    /// StaticResource in its templates, so they must be set before any view is created.
    /// </summary>
    private void ApplyTouchResources()
    {
        Resources["PaneToggleButtonHeight"] = 48d;
        Resources["PaneToggleButtonWidth"] = 48d;
        Resources["PaneToggleButtonHeightGridLength"] = new Avalonia.Controls.GridLength(48);
        Resources["NavigationViewItemOnLeftMinHeight"] = 48d;
    }
}
