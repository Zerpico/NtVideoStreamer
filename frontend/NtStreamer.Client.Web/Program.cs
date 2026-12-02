using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.FluentUI.AspNetCore.Components;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.Client.Shared.Services;
using NtStreamer.Client.Web.Components;
using NtStreamer.Client.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Веб-версия работает только с сервером, с которого загружена. ServerAddress задаётся только
// при отладке (appsettings.Development.json), когда клиент раздаёт dev-сервер, а не NtStreamer.
var address = ServerCatalog.NormalizeAddress(new Uri(builder.Configuration["ServerAddress"] ?? builder.HostEnvironment.BaseAddress));
builder.Services.AddServerCatalog(new FixedServerStore(new ServerInfo("origin", address.Host, address)));

builder.Services.AddFluentUIComponents();
builder.Services.AddSingleton<IFormFactor, FormFactor>();
builder.Services.AddSingleton<IWindowViewport, JsWindowViewport>();

LiveChartsSetup.Configure();

await builder.Build().RunAsync();
