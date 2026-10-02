using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Browser;
using Frontend;
using Frontend.Browser;
using Frontend.Composition;
using Frontend.Navigation;
using Frontend.Servers;
using Microsoft.Extensions.DependencyInjection;

internal sealed partial class Program
{
    private static Task Main(string[] args) =>
        BuildAvaloniaApp()
            .WithInterFont()
            .UsePlatformServices(ConfigureServices)
            .StartBrowserAppAsync("out");

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>();

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<INavigationPlatform, BrowserNavigationPlatform>();
        // The browser app works only with the server it was loaded from.
        services.AddSingleton<IServerStore>(new FixedServerStore(
            new ServerInfo("origin", "NtStreamer", new Uri(GetOrigin()))));
    }

    [JSImport("getOrigin", "host")]
    private static partial string GetOrigin();
}
