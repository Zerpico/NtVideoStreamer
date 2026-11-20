using System;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Desktop.Playback;
using NtStreamer.Client.Ui;
using NtStreamer.Client.Ui.Abstractions;

namespace NtStreamer.Client.Desktop;

internal sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .UsePlatformServices(ConfigureServices);

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<INavigationPlatform, InAppNavigationPlatform>();
        services.AddSingleton<IServerStore, FileServerStore>();
        services.AddSingleton(DesktopInteractionHints.Create());
        services.AddSingleton<IPlayerFactory, DesktopPlayerFactory>();
    }
}
