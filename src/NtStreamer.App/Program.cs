using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NtStreamer.App.Commands;
using NtStreamer.App.Configuration;
using NtStreamer.Codec;
using NtStreamer.Core.Configuration;
using NtStreamer.Http;
using Serilog;
using Serilog.Events;
using BeetleX;
using NtStreamer.Rtsp;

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
                .Enrich.FromLogContext()
                .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware",
                    LogEventLevel.Warning)
                .WriteTo.Console(theme: Serilog.Sinks.Console.LogThemes.LogThemes.SystemColored);
        });

        builder.Host
            .UseHttpServer()
            .UseRtspServer();
        var app = builder.Build().ConfigureHttp();

        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());
        app.Services.GetRequiredService<ServerBuilder<NetProgram, User>>().Run();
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
        {
            Log.CloseAndFlush();
        }
    }
}