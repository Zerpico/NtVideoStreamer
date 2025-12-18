using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;
using NtStreamer.Frontend.Api;

namespace NtStreamer.Frontend;

internal class Program
{
    static async Task Main(string[] args)
    {
        var builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<Root>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");
        builder.Services.AddMudServices();
        builder.Services.AddScoped(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var baseUrl = "http://localhost:8080";//configuration["BaseUrl"];                

            return string.IsNullOrEmpty(baseUrl)
                ? new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) }
                : new HttpClient { BaseAddress = new Uri(baseUrl) };
        });

        builder.Services.AddScoped<IServerInfoApi, ServerInfoApi>();
        builder.Services.AddMudServices();

        await builder.Build().RunAsync();
    }
}

