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

        var app = builder.Build().ConfigureHttp();
        app.UseSerilogRequestLogging();
        app.Logger.LogInformation("start");

        FFmpegEngine.Initialize(app.Services.GetRequiredService<ILogger<FFmpegEngine>>());
        EventLoopPool.Instance.Init();


        //var hr = MediaFoundation.MF.CreateAttributes(1);
        var hres = MediaFoundation.MF.EnumVideoDeviceSources(out var videos);
        hres = videos[0].GetAllocatedString(MediaFoundation.MFAttributesClsid.MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, out var name);
        hres = videos[0].GetAllocatedString(MediaFoundation.MFAttributesClsid.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, out var symlink);

        hres = videos[0].ActivateObject(typeof(IMFMediaSource).GUID, out var ppv);

        var source = (IMFMediaSource)ppv;
        hres = MF.CreateSourceReaderFromMediaSource(source, out var sourceReader);
        var mediaType = GetBestMediaType(sourceReader);
        sourceReader.SetCurrentMediaType(SourceReaderFirstStream.FirstVideoStream, mediaType);
        while (true)
        {
            hres = sourceReader.ReadSample(SourceReaderStreams.FirstVideoStream, MediaFoundation.ReadWrite.MF_SOURCE_READER_CONTROL_FLAG.None,
             out int streamIndex, out var flag, out var timestamp, out IMFSample sample);

            if (hres != HResult.S_OK)
                break;

            if (sample != null)
            {
                sample.ConvertToContiguousBuffer(out var buffer);

                CopyBuffer(buffer, out var data);

                File.WriteAllBytes("frame.yuv", data);

                Marshal.ReleaseComObject(sample);
                Marshal.ReleaseComObject(buffer);
            }

        }
        //await app.Services.GetRequiredService<BeetleX.ServerBuilder<NetProgram, User>>().Run();
        await app.RunAsync();
    }

    private static IMFMediaType GetBestMediaType(IMFSourceReader sourceReader)
    {
        int dwMediaTypeIndex = 0;
        IMFMediaType nativeMediaType;

        while (true)
        {
            var res = sourceReader.GetNativeMediaType(SourceReaderFirstStream.FirstVideoStream, dwMediaTypeIndex++, out nativeMediaType);

            res = nativeMediaType.GetGUID(MFAttributesClsid.MF_MT_SUBTYPE, out var gidValue);

            nativeMediaType.GetUINT64(MFAttributesClsid.MF_MT_FRAME_SIZE, out var frameSize);
            MediaFoundation.MFExtern.MFGetAttributeSize(nativeMediaType, MFAttributesClsid.MF_MT_FRAME_SIZE, out var w, out var h);

            if (
                        gidValue != MFMediaType.RGB24 &&
                        gidValue != MFMediaType.RGB32 &&
                        gidValue != MFMediaType.RGB555 &&
                        gidValue != MFMediaType.RGB565 &&
                        gidValue != MFMediaType.RGB8 &&
                        gidValue != MFMediaType.I420 &&
                        gidValue != MFMediaType.IYUV &&
                        gidValue != MFMediaType.NV11 &&
                        gidValue != MFMediaType.NV12 &&
                        gidValue != MFMediaType.UYVY &&
                        gidValue != MFMediaType.Y41P &&
                        gidValue != MFMediaType.Y41T &&
                        gidValue != MFMediaType.Y42T &&
                        gidValue != MFMediaType.YUY2 &&
                        gidValue != MFMediaType.YVU9 &&
                        gidValue != MFMediaType.YV12 &&
                        gidValue != MFMediaType.YVYU &&

                        //gidValue != MFMediaType.I422 &&
                        //gidValue != MFMediaType.I444 &&
                        gidValue != MFMediaType.P010 &&
                        gidValue != MFMediaType.P016 &&
                        gidValue != MFMediaType.P210 &&
                        gidValue != MFMediaType.P216 &&
                        gidValue != MFMediaType.v210 &&
                        gidValue != MFMediaType.v216 &&
                        gidValue != MFMediaType.v410 &&
                        gidValue != MFMediaType.Y210 &&
                        gidValue != MFMediaType.Y216 &&
                        gidValue != MFMediaType.Y410 &&
                        gidValue != MFMediaType.Y416
                        )
                continue;

            break;

        }


        return nativeMediaType;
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

    public static unsafe bool CopyBuffer(IMFMediaBuffer buffer, out byte[] sampleBytes)
    {
        bool ret = false;
        try
        {
            var res = buffer.Lock(out var data, out var maxLength, out var currentLength);
            var sampleSize = currentLength;
            sampleBytes = new byte[sampleSize];
            if (sampleBytes != null)
            {
                Marshal.Copy(data, sampleBytes, 0, currentLength);
            }
            ret = true;
        }
        finally
        {
            buffer.SetCurrentLength(0);
            buffer.Unlock();
        }

        return ret;
    }
}