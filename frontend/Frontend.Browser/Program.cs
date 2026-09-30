using System.Threading.Tasks;
using Avalonia;
using Avalonia.Browser;
using Frontend;
using Frontend.Browser;
using Frontend.Navigation;
using Microsoft.Extensions.DependencyInjection;

internal sealed partial class Program
{
    private static Task Main(string[] args)
    {
        App.ConfigurePlatformServices = services =>
            services.AddSingleton<INavigationPlatform, BrowserNavigationPlatform>();

        return BuildAvaloniaApp()
            .WithInterFont()
            .StartBrowserAppAsync("out");
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>();
}
