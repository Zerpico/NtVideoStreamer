using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.App.Commands;
using NtStreamer.App.Configuration;
using NtStreamer.Core.Configuration;
using NtStreamer.Application;
using NtStreamer.Application.Abstractions;
using NtStreamer.Core.Access;
using NtStreamer.Http;
using NtStreamer.Rtsp;
using NtStreamer.Rtmp;
using NtStreamer.Telemetry;
using NtStreamer.Infrastructure;
using Serilog;
using Serilog.Events;
using NtStreamer.Codec;
using NtStreamer.Delivery;
using NtStreamer.Devices;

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
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = args,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });

        builder.Services.AddWindowsService(options => options.ServiceName = "NtStreamer");

        // Режим доступа задаётся только окружением и фиксируется на всё время работы процесса.
        builder.Services.AddSingleton<IServerAccessPolicy>(ServerAccessPolicy.FromEnvironment());

        builder.AddCustomConfiguration<ServerConfig>();

        builder.Services.Configure<CommonConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Common)));
        builder.Services.PostConfigure<CommonConfig>(options => options.NormalizeLegacyValues());
        builder.Services.Configure<HttpConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Http)));
        builder.Services.Configure<RtspConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Rtsp)));
        builder.Services.Configure<RtmpConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Rtmp)));
        builder.Services.Configure<MuxerConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Muxer)));
        builder.Services.PostConfigure<MuxerConfig>(options => options.NormalizeLegacyValues());
        builder.Services.Configure<RealtimeConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Realtime)));
        builder.Services.Configure<StorageConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Storage)));

        builder.Services.AddSerilog((c, loggerConfiguration) =>
        {
            ServerConfig config = c.GetRequiredService<IOptions<ServerConfig>>().Value;

            var httpLogLevel = (LogEventLevel)config.Http.LogLevel;
            var rtspLogLevel = (LogEventLevel)config.Rtsp.LogLevel;
            var rtmpLogLevel = (LogEventLevel)config.Rtmp.LogLevel;
            var commonLogLevel = (LogEventLevel)config.Common.LogLevel;

            const string shortContext =
                "Replace(Substring(Coalesce(SourceContext, ''), " +
                "LastIndexOf(Coalesce(SourceContext, ''), '.') + 1), 'Middleware', '')";
            const string displayContext =
                "if Length(" + shortContext + ") > 22 " +
                "then Concat(Substring(" + shortContext + ", 0, 20), '..') " +
                "else " + shortContext;

            loggerConfiguration
                .MinimumLevel.Is(commonLogLevel)
                .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Http.Result", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogEventLevel.Warning)
                .MinimumLevel.Override("NtStreamer.App.FFmpegEngine", LogEventLevel.Warning)
                .MinimumLevel.Override("NtStreamer.Http", httpLogLevel)
                .MinimumLevel.Override("Serilog.AspNetCore.RequestLoggingMiddleware", httpLogLevel)
                .MinimumLevel.Override("NtStreamer.Rtsp", rtspLogLevel)
                .MinimumLevel.Override("NtStreamer.Rtmp", rtmpLogLevel)
                .Enrich.FromLogContext()
                .Enrich.WithMachineName()
                .WriteTo.Console(new Serilog.Templates.ExpressionTemplate(
                    "[{@t:HH:mm:ss} {@l:u3}] " +
                    "{Concat('[', (" + displayContext + "), ']'),-24} " +
                    "{@m}\n{@x}",
                    theme: Serilog.Templates.Themes.TemplateTheme.Sixteen));
        });

        builder.UseStreamingCore();
        builder.Services.AddSingleton<ISourceFactory, SourceFactory>();
        builder.UseHttpServer();
        builder.UseRtspServer();
        builder.UseRtmpServer();
        builder.UseTelemetry();
        builder.UseCodecServices();
        builder.AddDelivery();
        builder.UseMediaFileStorage();
        builder.UseCaptureDevices();
        WebApplication app = builder.Build().ConfigureHttp();

        app.UseSerilogRequestLogging();
        app.Logger.LogInformation("Start ..");

        if (app.Environment.IsDevelopment())
        {
            app.MapSwagger();
            app.MapSwaggerUI();
        }
        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());
        await app.RunAsync();
    }

    private static void TaskSchedulerOnUnobservedTaskException(object? sender,
        UnobservedTaskExceptionEventArgs unobservedTaskExceptionEventArgs)
    {
        unobservedTaskExceptionEventArgs.SetObserved();
        Log.Error(unobservedTaskExceptionEventArgs.Exception, "Unobserved task exception in the main AppDomain");
    }

    private static void CurrentDomainOnUnhandledException(object sender,
        UnhandledExceptionEventArgs unhandledExceptionEventArgs)
    {
        Log.Fatal(unhandledExceptionEventArgs.ExceptionObject as Exception,
            "Unhandled exception in the main AppDomain (terminating: {IsTerminating}): {ExceptionObjectType}",
            unhandledExceptionEventArgs.IsTerminating, unhandledExceptionEventArgs.ExceptionObject.GetType());
        if (unhandledExceptionEventArgs.IsTerminating)
        {
            Log.CloseAndFlush();
        }
    }
}
