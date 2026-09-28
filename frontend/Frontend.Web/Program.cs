using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using NtStreamer.Frontend.Web;
using NtStreamer.Frontend.Shared.Services;
using NtStreamer.Frontend.Shared.Services.Telemetry;
using NtStreamer.Frontend.Web.Services;
using NtStreamer.SDK;
using AntDesign.ProLayout;
using NtStreamer.SDK.Serialization;
using System.Text.Json;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// По умолчанию - origin, с которого браузер забрал саму страницу: фронт публикуется внутрь
// NtStreamer, значит API лежит там же. Адрес автоматически совпадает с тем, что набрали
// в адресной строке (localhost:8080 или 192.168.4.1:8080), запросы одноисточниковые и
// CORS не задействуется. ApiBaseUrl из wwwroot/appsettings*.json переопределяет это -
// нужно, когда фронт поднят отдельным dev-сервером на своём порту
// (см. wwwroot/appsettings.Development.json).
var apiBaseUrl = builder.Configuration.GetValue<string>("ApiBaseUrl");
if (string.IsNullOrWhiteSpace(apiBaseUrl))
    apiBaseUrl = builder.HostEnvironment.BaseAddress;

builder.Services.Configure<JsonSerializerOptions>(NtStreamerJsonOptions.Configure);
builder.Services.AddAntDesign();
builder.Services.Configure<ProSettings>(builder.Configuration.GetSection("ProSettings"));
builder.Services.AddSingleton<IFormFactor, FormFactor>();
builder.Services.AddSingleton(new ApiEndpoint(apiBaseUrl));
        builder.Services.AddSingleton<StreamUrlBuilder>();
builder.Services.AddNtStreamerClient(apiBaseUrl);
builder.Services.AddTelemetryClient();
builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

await builder.Build().RunAsync();
