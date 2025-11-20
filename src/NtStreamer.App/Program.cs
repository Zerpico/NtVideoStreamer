using System.Runtime.InteropServices;
using MediaFoundation;
using MediaFoundation.ReadWrite;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NtStreamer.App.Commands;
using NtStreamer.App.Configuration;
using NtStreamer.Codec;
using NtStreamer.Common;
using NtStreamer.Core.Configuration;
using NtStreamer.Http;
using NtStreamer.Rtsp;
using Serilog;
using Serilog.Events;
using Serilog.Templates;

namespace NtStreamer.App;

internal static class Program
{
    internal static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomainOnUnhandledException;
        TaskScheduler.UnobservedTaskException += TaskSchedulerOnUnobservedTaskException;

        var host = new CommandLineHost(RunServer);
        return await host.RunAsync(args);
    }

    private static async Task RunServer(string[] args)
    {
        var builder = WebApplication.CreateSlimBuilder(args);

        builder.AddCustomConfiguration<ServerConfig>();
        builder.Services.Configure<ServerConfig>(builder.Configuration);

        builder.Services.AddHttpClient();
        builder.Services.AddSerilog((c, loggerConfiguration) =>
        {
            loggerConfiguration
                .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Http.Result", LogEventLevel.Warning)
                .WriteTo.Console(new Serilog.Templates.ExpressionTemplate(
                    "[{@t:HH:mm:ss} {@l:u3}]" +
                    "{#if SourceContext is not null} [{Replace(Substring(SourceContext, LastIndexOf(SourceContext, '.') + 1),'Middleware','')}]\t{#end}" +
                    "{@m}\n{@x}"
                    , theme: Serilog.Templates.Themes.TemplateTheme.Code))
                .Enrich.FromLogContext()
                .Enrich.WithMachineName();
        });

        builder.UseHttpServer();
        builder.UseRtspServer();

        var devs = Sources.WebCam.VideoDeviceFactory.GetVideoDevices();

        var app = builder.Build().ConfigureHttp();
        app.UseSerilogRequestLogging();
        app.Logger.LogInformation("start");

        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());
        EventLoopPool.Instance.Init();
        await app.RunAsync();
    }
}