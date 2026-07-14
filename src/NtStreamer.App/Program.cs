using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.App.Commands;
using NtStreamer.App.Configuration;
using NtStreamer.Core;
using NtStreamer.Core.Configuration;
using NtStreamer.Http;
using NtStreamer.Rtsp;
using NtStreamer.Sources.Generator;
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
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = args,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });

        builder.AddCustomConfiguration<ServerConfig>();
        builder.Services.Configure<ServerConfig>(builder.Configuration);
        builder.Services.Configure<CommonConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Common)));
        builder.Services.Configure<HttpConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Http)));
        builder.Services.Configure<RtspConfig>(builder.Configuration.GetSection(nameof(ServerConfig.Rtsp)));

        builder.Services.AddHttpClient();
        builder.Services.AddSerilog((c, loggerConfiguration) =>
        {
            var config = c.GetRequiredService<IOptions<ServerConfig>>().Value;

            var httpLogLevel = (LogEventLevel)config.Http.LogLevel;
            var rtspLogLevel = (LogEventLevel)config.Rtsp.LogLevel;
            var commonLogLevel = (LogEventLevel)config.Common.LogLevel;

            loggerConfiguration
                .MinimumLevel.Is(commonLogLevel)
                .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.AspNetCore.Http.Result", LogEventLevel.Warning)
                .MinimumLevel.Override("NtStreamer.Codec.FFmpegEngine", LogEventLevel.Warning)
                .MinimumLevel.Override("NtStreamer.Http", httpLogLevel)
                .MinimumLevel.Override("NtStreamer.Rtsp", rtspLogLevel)
                .MinimumLevel.Override("NtStreamer.Common", commonLogLevel)
                .WriteTo.Console(new Serilog.Templates.ExpressionTemplate(
                    "[{@t:HH:mm:ss} {@l:u3}]" +
                    "{#if SourceContext is not null} [{Replace(Substring(SourceContext, LastIndexOf(SourceContext, '.') + 1),'Middleware','')}]\t{#end}" +
                    "{@m}\n{@x}"
                    , theme: Serilog.Templates.Themes.TemplateTheme.Sixteen))
                .Enrich.FromLogContext()
                .Enrich.WithMachineName();
        });

        builder.UseStreamingCore();
        builder.UseHttpServer();
        builder.UseRtspServer();

        var app = builder.Build().ConfigureHttp();
        app.UseSerilogRequestLogging();
        app.Logger.LogInformation("Start ..");
        app.MapSwagger();
        app.MapSwaggerUI();
        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());

        // ─── DEMO: запускаем синтетический H264-источник как продьюсера StreamingCore ───
        // После запуска любое RTSP/WebRTC/... подключение к каналу "/live/ch0" будет
        // получать живой H.264 поток 640x480@25fps.
        var streamingCore = app.Services.GetRequiredService<StreamingCore>();
        // var generatorLogger = app.Services.GetRequiredService<ILogger<H264GeneratorProducer>>();
        // var demoProducer = new H264GeneratorProducer("/live/ch0", 640, 480, 25, generatorLogger);

        var fileSource = new Sources.File.FileSource("/live/ch0", @"E:\testVideo\audio_video_sync_test3.mp4", app.Services.GetRequiredService<ILogger<Sources.File.FileSource>>());
        app.Lifetime.ApplicationStarted.Register(() =>
         {
             _ = Task.Run(async () =>
             {
                 try
                 {
                     await streamingCore.AttachProducerAsync(fileSource, app.Lifetime.ApplicationStopping);
                     // app.Logger.LogInformation("Demo H264 generator producer attached to /live/ch0");
                 }
                 catch (Exception ex)
                 {
                     app.Logger.LogError(ex, "Failed to attach demo H264 generator producer");
                 }
             });
         });

        app.Lifetime.ApplicationStopping.Register(() =>
        {
            try
            {
                streamingCore.DetachProducerAsync(fileSource, CancellationToken.None)
                             .GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                app.Logger.LogWarning(ex, "Failed to detach demo H264 generator producer");
            }
        });

        // ─── DEMO: пишем видео-трек "/live/ch0" в файл (Annex-B .h264) ───
        // Просто пример использования MediaSubscriberBase.
        // _ = Task.Run(async () =>
        // {
        //     var stopping = app.Lifetime.ApplicationStopping;
        //     try
        //     {
        //         // Дождаться, пока продьюсер привяжется и канал появится.
        //         MediaChannel? channel = null;
        //         while (!stopping.IsCancellationRequested)
        //         {
        //             channel = streamingCore.TryGetChannel("/live/ch0");
        //             if (channel != null && channel.HasProducer) break;
        //             await Task.Delay(200, stopping);
        //         }
        //         if (channel == null) return;

        //         var dumpPath = Path.Combine(AppContext.BaseDirectory, "dump.h264");
        //         var sinkLogger = app.Services.GetRequiredService<ILogger<FileVideoSinkSubscriber>>();
        //         var sink = new FileVideoSinkSubscriber(channel, dumpPath, videoTrackIndex: 0, logger: sinkLogger);
        //         channel.Subscribe(sink);

        //         app.Logger.LogInformation("FileVideoSink subscribed; dumping to '{Path}'", dumpPath);

        //         stopping.Register(() => sink.Dispose());
        //     }
        //     catch (OperationCanceledException) { /* shutdown */ }
        //     catch (Exception ex)
        //     {
        //         app.Logger.LogError(ex, "Failed to start file sink subscriber");
        //     }
        // });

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