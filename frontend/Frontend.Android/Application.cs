using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Frontend.Navigation;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Android
{
    [Application]
    public class Application : AvaloniaAndroidApplication<App>
    {
        protected Application(nint javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        {
        }

        protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
        {
            // Must be set before App.OnFrameworkInitializationCompleted builds the service provider.
            App.ConfigurePlatformServices = services =>
                services.AddSingleton<INavigationPlatform, AndroidNavigationPlatform>();

            return base.CustomizeAppBuilder(builder)
            .WithInterFont();
        }
    }
}
