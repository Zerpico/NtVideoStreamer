using BeetleX;
using Microsoft.Extensions.Logging;
using NtStreamer.Rtsp;
using Serilog;
using NtStreamer.Codec;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Http;
using Serilog.Events;

namespace NtStreamer.App;

internal static class Program
{
    internal static int Main(string[] args)
    {
        var hostBuilder = Host.CreateDefaultBuilder(args);
        hostBuilder.ConfigureServices((_, services) =>
        {
            services.AddHttpClient();

            services.AddSerilog((c, loggerConfiguration) =>
            {
                loggerConfiguration
                    .Enrich.FromLogContext()
                    .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", LogEventLevel.Warning)
                    .MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogEventLevel.Warning)
                    .WriteTo.Console(theme: Serilog.Sinks.Console.LogThemes.LogThemes.SystemColored);
            });
        });

        var app = hostBuilder
            .UseHttpServer()
            .UseRtspServer()
            .Build();

        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());

        var rtspserver = app.Services.GetRequiredService<ServerBuilder<NetProgram, User>>().Run();
        app.Run();

        return 0;
    }
}