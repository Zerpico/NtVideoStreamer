using Foundation;
using UIKit;
using Avalonia;
using Avalonia.Controls;
using Avalonia.iOS;
using Avalonia.Media;
using Frontend.Composition;
using Frontend.Navigation;
using Frontend.Presentation.Interaction;
using Frontend.Servers;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.iOS;

// The UIApplicationDelegate for the application. This class is responsible for launching the 
// User Interface of the application, as well as listening (and optionally responding) to 
// application events from iOS.
[Register("AppDelegate")]
#pragma warning disable CA1711 // Identifiers should not have incorrect suffix
public partial class AppDelegate : AvaloniaAppDelegate<App>
#pragma warning restore CA1711 // Identifiers should not have incorrect suffix
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        return base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .UsePlatformServices(ConfigureServices);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<INavigationPlatform, InAppNavigationPlatform>();
        services.AddSingleton<IServerStore, FileServerStore>();
        services.AddSingleton<IInteractionHints>(new FixedInteractionHints(InteractionMode.Touch));
    }
}
