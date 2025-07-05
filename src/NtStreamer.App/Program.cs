using System.Drawing;
using BeetleX;
using FFmpeg.AutoGen;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using NtStreamer.Rtsp;
using Serilog;
using NtStreamer.Codec;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Codec.Common;
using NtStreamer.Codec.Configuration;
using NtStreamer.Codec.Helpers;
using NtStreamer.Codec.MediaEncoder;
using NtStreamer.Codec.Utils;
using NtStreamer.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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


        byte[] tvTest = File.ReadAllBytes(@"E:\testVideo\tvTest.yuv");
        var tvFrame = VideoFrame.Create(new(640, 480), AVPixelFormat.AV_PIX_FMT_YUV420P);

        unsafe
        {
            byte_ptrArray4 _dataT = new();
            int_array4 _linesizeT = new();

            fixed (byte* ppt = &tvTest[0])
                ffmpeg.av_image_fill_arrays(ref _dataT, ref _linesizeT, ppt, AVPixelFormat.AV_PIX_FMT_YUV420P, 640, 480, 1);

            var yData = new Span<byte>(_dataT[0], 640 * 480);
            var uData = new Span<byte>(_dataT[1], (640 * 480)/4);
            var vData = new Span<byte>(_dataT[2], (640 * 480) / 4);
            for (int i = 0; i < 8; i++)
            {
                var dy = yData[new Range(i * (640 / 8), (i+1) * (640 / 8))].ToArray().GroupBy(x=>x).Select(g=> new { Name = g.Key, Count = g.Count() });
                var du = uData[new Range(i*(640 / 8), (i + 1) * (640 / 8))].ToArray().GroupBy(x => x).Select(g => new { Name = g.Key, Count = g.Count() });
                var dv = vData[new Range(i *(640 / 8), (i + 1) * (640 / 8))].ToArray().GroupBy(x => x).Select(g => new { Name = g.Key, Count = g.Count() });
            }
        }

        var encoderConfig = new VideoEncoderSettings(640, 480, 30, AVCodecID.AV_CODEC_ID_H264)
        {
            EncoderPreset = EncoderPreset.Fast,
            CRF = 17,
            VideoFormat = AVPixelFormat.AV_PIX_FMT_YUV420P,
            CodecOptions = new()
            {
                ["profile"] = "baseline",
                ["preset"] = "fast",
                ["tune"] = "zerolatency"
            }
        };
        var encoder = EncoderFactory.CreateVideoEncoder(encoderConfig);
        var videoFrame = VideoFrame.Create(new Size(640, 480), AVPixelFormat.AV_PIX_FMT_YUV420P);
        var imageData = ImageData.CreatePooled(new Size(640, 480), AVPixelFormat.AV_PIX_FMT_YUV420P);

        
        for (int i = 0; i < 50; i++)
        {
            generate_yuv_frame(640, 480, imageData.Data);

            unsafe
            {
                byte_ptrArray4 _data = new();
                int_array4 _linesize = new();

                fixed (byte* ptr = imageData.Data)
                    ffmpeg.av_image_fill_arrays(ref _data, ref _linesize, ptr, AVPixelFormat.AV_PIX_FMT_YUV420P, 640, 480, 4);

                videoFrame.Pointer->data.UpdateFrom(_data);
                videoFrame.Pointer->linesize.UpdateFrom(_linesize);
            }

            //generate_yuv_frame(640, 480, imageData.Data);
           // videoFrame.UpdateFromBitmap(imageData);
            videoFrame.PresentationTimestamp = i.ToTimestamp(ffmpeg.av_d2q(30, 100),  encoderConfig.TimeBase);
            encoder.Push(videoFrame);
        }

        var f = unchecked((byte)-136);
        // int[,] my2DArray = new int[4, 2];

        app.Services.GetRequiredService<IServer>().Open();
        app.Run();

        return 0;
    }

    static void generate_yuv_frame(int width, int height, Span<byte> buffer)
    {
        int stripeWidth = width / 8;
        int yPlaneSize = width * height;
        int uvPlaneSize = (width / 2) * (height / 2);

        // Заполнение Y-плана
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int stripe = x / stripeWidth;
                if (stripe >= 8) stripe = 7; // Обработка остатка
                int pos = y * width + x;
                buffer[pos] = BarColors[stripe,0];
            }
        }

        // Заполнение U и V-планов (субсэмплировано 2x2)
        for (int y = 0; y < height / 2; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                int stripe = x * 2 / stripeWidth;
                if (stripe >= 8) stripe = 7;
                int uPos = yPlaneSize + y * (width / 2) + x;
                int vPos = uPos + uvPlaneSize;
                buffer[uPos] = BarColors[stripe,1];
                buffer[vPos] = BarColors[stripe,2];
            }
        }
    }

    private static readonly byte[,] BarColors = new byte[8, 3]
    {
        {235,128,128},     //белый
        {210,16,146},    //желтый
        {163,0,58},   // бирюзовый
        {151,128,128},  //зеленый
        {101,128,128},  // фиолетовый
        {75,55,25},    //красный
        {41,95,229},  //синий
        {16,128,128}  // черный
    };

    //private static readonly byte[,] BarColors = new byte[8, 3]
    //{
    //    {255, 255, 255},     //белый
    //    {251, 254, 13},    //желтый
    //    {20, 255, 250},   // бирюзовый
    //    {21, 255, 10},    //зеленый
    //    {233, 1, 247},    // фиолетовый
    //    {230, 0, 2},     //красный
    //    {4, 1, 242},    //синий
    //    {0, 0, 0}       // черный
    //};
}