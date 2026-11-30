using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.Client.Shared.Services;
using NtStreamer.Client.Android.Services;

namespace NtStreamer.Client.Android;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            });

        // Add device-specific services used by the NtStreamer.Client.Shared project
        builder.Services.AddSingleton<IFormFactor, FormFactor>();
        builder.Services.AddServerCatalog(new FileServerStore(FileSystem.AppDataDirectory));

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddFluentUIComponents();

        #if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}
