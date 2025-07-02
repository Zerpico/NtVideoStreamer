using BeetleX;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using NtStreamer.Rtsp;
using Serilog;
using NtStreamer.Codec;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Http;

namespace NtStreamer.App;

internal static class Program
{
    internal static int Main(string[] args)
    {
        var hostBuilder = Host.CreateDefaultBuilder(args);
        hostBuilder.ConfigureServices((_, services) =>
        {
            services.AddHttpClient();
        });

        hostBuilder.UseSerilog((_, loggerConfiguration) =>
        {
            loggerConfiguration
                .Enrich.FromLogContext()
                .WriteTo.Console(theme: Serilog.Sinks.Console.LogThemes.LogThemes.SystemColored);
        });

        var app = hostBuilder
            .UseHttpServer()
            .UseRtspServer()
            .Build();

        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());
        app.Services.GetRequiredService<IServer>().Open();
        app.Run();

        return 0;
    }
}