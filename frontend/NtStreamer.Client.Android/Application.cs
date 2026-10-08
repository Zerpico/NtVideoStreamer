using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Android;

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
        services.AddSingleton<IPlayerFactory, AndroidPlayerFactory>();
    }
}
