using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using NtStreamer.Client.Desktop.Components;
using NtStreamer.Client.Desktop.Services;
using NtStreamer.Client.Shared;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.Client.Shared.Services;
using Photino.Blazor;

namespace NtStreamer.Client.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var builder = PhotinoBlazorApp.CreateBuilder(args);

        var viewport = new PhotinoWindowViewport();
        builder.Services.AddSingleton<IFormFactor, FormFactor>();
        builder.Services.AddSingleton<IWindowViewport>(viewport);
        builder.Services.AddServerCatalog(new FileServerStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.DataFolderName)));
        builder.Services.AddFluentUIComponents();
        builder.RootComponents.Add<HostRoutes>("#app");
        builder.RootComponents.Add<Microsoft.AspNetCore.Components.Web.HeadOutlet>("head::after");

#if DEBUG
        builder.Logging.AddDebug();
#endif

        using var app = builder.Build();
        app.MainWindow.SetTitle(AppInfo.Name);
        viewport.Attach(app.MainWindow);
        return app.Run();
    }
}
