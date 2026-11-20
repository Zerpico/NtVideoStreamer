using System;
using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Browser;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Ui;

namespace NtStreamer.Client.Browser;

internal sealed partial class Program
{
    /// <summary>Id of the only server of the browser app: the one it was loaded from.</summary>
    private const string OriginServerId = "origin";

    private static Task Main(string[] args) =>
        BuildAvaloniaApp()
            .WithInterFont()
            .UsePlatformServices(ConfigureServices)
            .StartBrowserAppAsync("out");

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<INavigationPlatform, BrowserNavigationPlatform>();
        services.AddSingleton<IInteractionHints, BrowserInteractionHints>();
        services.AddSingleton<IPlayerFactory, BrowserPlayerFactory>();
        services.AddSingleton<IClipboardService, BrowserClipboardService>();
        // The browser app works only with the server it was loaded from.
        services.AddSingleton<IServerStore>(new FixedServerStore(
            new ServerInfo(OriginServerId, AppInfo.Name,
#if DEBUG
                new Uri("http://localhost:8080")
#else
                new Uri(GetOrigin())
#endif
            )));
    }

    [JSImport("getOrigin", "host")]
    private static partial string GetOrigin();
}
