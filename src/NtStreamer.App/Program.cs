using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.App.Commands;
using NtStreamer.App.Configuration;
using NtStreamer.Codec;
using NtStreamer.Codec.Format;
using NtStreamer.Common;
using NtStreamer.Common.EventLoops;
using NtStreamer.Core.Configuration;
using NtStreamer.Http;
using NtStreamer.Rtsp;
using NtStreamer.Sources.MediaFile;
using Serilog;
using Serilog.Events;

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
            var config = c.GetRequiredService<IOptions<ServerConfig>>().Value;
            var httpLogLevel = (LogEventLevel)config.Http.LogLevel;
            var rtspLogLevel = (LogEventLevel)config.Rtsp.LogLevel;
            var commonLogLevel = (LogEventLevel)config.Common.LogLevel;

            loggerConfiguration
                .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Http.Result", LogEventLevel.Warning)
                .MinimumLevel.Override("NtStreamer.Http", httpLogLevel)
                .MinimumLevel.Override("NtStreamer.Rtsp", rtspLogLevel)
                .MinimumLevel.Override("NtStreamer.Common", commonLogLevel)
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

        var app = builder.Build().ConfigureHttp();
        app.UseSerilogRequestLogging();
        app.Logger.LogInformation("Start ..");
        Common.Log.Logger.SetLoggerFactory(app.Services.GetRequiredService<ILoggerFactory>());
        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());
        EventLoopPool.Instance.Init();

        Common.Log.Logger.LogDebug("hello log");

        var mux = FormatContext.Open(@"E:\testVideo\auto.mp4");
        mux.TryReadNextPacket(out var packet);

        var source = MediaSource.GetOrCreate("ch0", "vhost", "file", "default", () =>
        {
            return new FrameMediaSource(new UrlParser("file://localhost/ch0 ")
            {
                Protocol = "file",
                Type = "default",
                Vhost = "vhost"
            });
        });


        await app.RunAsync();
    }

    private static void TaskSchedulerOnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs unobservedTaskExceptionEventArgs)
    {
        unobservedTaskExceptionEventArgs.SetObserved();
        Log.Error(unobservedTaskExceptionEventArgs.Exception, "Unobserved task exception in the main AppDomain");
    }

    private static void CurrentDomainOnUnhandledException(object sender, UnhandledExceptionEventArgs unhandledExceptionEventArgs)
    {
        Log.Fatal(unhandledExceptionEventArgs.ExceptionObject as Exception, "Unhandled exception in the main AppDomain (terminating: {IsTerminating}): {ExceptionObjectType}", unhandledExceptionEventArgs.IsTerminating, unhandledExceptionEventArgs.ExceptionObject.GetType());
        if (unhandledExceptionEventArgs.IsTerminating)
            Log.CloseAndFlush();
    }
}