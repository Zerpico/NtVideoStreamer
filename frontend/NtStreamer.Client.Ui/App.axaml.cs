using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Controls;
using NtStreamer.Client.Ui.ViewModels;
using NtStreamer.Client.Ui.Services;
using NtStreamer.Client.Ui.Views;

namespace NtStreamer.Client.Ui;

public partial class App : Application
{
    /// <summary>Platform services of the head project; set by <see cref="ClientBuilderExtensions.UsePlatformServices"/>.</summary>
    internal Action<IServiceCollection>? ConfigurePlatformServices { get; set; }

    public IServiceProvider Services { get; private set; } = null!;

    private int _servicesDisposed;

    public override void Initialize()
    {
        // LiveCharts2 (charts are Skia-drawn, not controls): register the Skia back-end, the built-in
        // mappers (DateTimePoint and friends) and the theme that follows the app's light/dark variant.
        LiveCharts.Configure(config => config
            .AddSkiaSharp()
            .AddDefaultMappers()
            .AddDefaultTheme());

        AvaloniaXamlLoader.Load(this);
#if DEBUG
        // Developer tools add noticeable overhead in WASM and are not usable there anyway.
        if (!OperatingSystem.IsBrowser())
        {
            this.AttachDeveloperTools();
        }
#endif
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = BuildServices();

        DataTemplates.Add(Services.GetRequiredService<PageViewTemplate>());

        // Touch resources are partly used as StaticResource by FluentAvalonia: applied before any view is created.
        InteractionModeService interaction = Services.GetRequiredService<InteractionModeService>();
        interaction.Initialize(this);

        Services.GetRequiredService<INavigationService>().Start();

        MainViewModel mainViewModel = Services.GetRequiredService<MainViewModel>();
        RootProvider rootProvider = Services.GetRequiredService<RootProvider>();

        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                MainWindow window = interaction.Track(new MainWindow { DataContext = mainViewModel });
                rootProvider.Root = window;
                desktop.MainWindow = window;

                // Иначе SignalR-соединения и server-scope'ы живут до убийства процесса.
                desktop.Exit += (_, _) => DisposeServices();
                break;
            case IActivityApplicationLifetime activity:
                // Android may create several activities during the app lifetime, each with its own view.
                activity.MainViewFactory = () =>
                {
                    MainView view = interaction.Track(new MainView { DataContext = mainViewModel });
                    rootProvider.Root = view;
                    return view;
                };
                break;
            case ISingleViewApplicationLifetime singleView:
                MainView single = interaction.Track(new MainView { DataContext = mainViewModel });
                rootProvider.Root = single;
                singleView.MainView = single;
                break;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void DisposeServices()
    {
        if (Interlocked.Exchange(ref _servicesDisposed, 1) != 0)
            return;

        try
        {
            (Services as IDisposable)?.Dispose();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"Service provider dispose failed: {exception}");
        }
    }

    private IServiceProvider BuildServices()
    {
        if (ConfigurePlatformServices is null)
        {
            throw new InvalidOperationException(
                "Platform services are not registered. Call AppBuilder.UsePlatformServices(...) in the head project.");
        }

        var services = new ServiceCollection();
        ConfigurePlatformServices(services);
        services.AddClient();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
#if DEBUG
            // Catches a singleton that depends on a server-scoped service and registrations that cannot be resolved.
            ValidateScopes = true, ValidateOnBuild = true,
#endif
        });
    }
}
