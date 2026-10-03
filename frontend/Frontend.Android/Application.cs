using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Frontend.Composition;
using Frontend.Navigation;
using Frontend.Presentation.Interaction;
using Frontend.Servers;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Android;

[Application]
public class Application : AvaloniaAndroidApplication<App>
{
    protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .UsePlatformServices(ConfigureServices);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<INavigationPlatform, AndroidNavigationPlatform>();
        services.AddSingleton<IServerStore, FileServerStore>();
        services.AddSingleton<IInteractionHints>(new FixedInteractionHints(InteractionMode.Touch));
    }
}
