using System.Collections.Concurrent;
using FFmpeg.AutoGen;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Devices;
using NtStreamer.Sources.Device;

namespace Sources.Tests;

/// <summary>
/// Живая камера и микрофон. Запускаются только явно; id устройств - из переменных
/// NTSTREAMER_TEST_CAMERA / NTSTREAMER_TEST_MIC (см. GET /api/v1/devices).
/// </summary>
public class DeviceSourceLiveTests
{
    private static readonly string CameraId = Environment.GetEnvironmentVariable("NTSTREAMER_TEST_CAMERA") ?? "video-c3fed8ed0db09cf5";
    private static readonly string MicId = Environment.GetEnvironmentVariable("NTSTREAMER_TEST_MIC") ?? "audio-5aa94116890b3b43";

    [Fact(Explicit = true)]
    public async Task Camera_Passthrough_PublishesKeyFrames()
    {
        var config = new DeviceSourceConfig { Path = "live", VideoDeviceId = CameraId };

        var packets = await RunAsync(config, TimeSpan.FromSeconds(3));

        packets.Should().NotBeEmpty();
        packets.Should().OnlyContain(p => p.Index == 0 && p.Key);
        packets.Select(p => p.Timestamp).Should().BeInAscendingOrder();
    }

    [Fact(Explicit = true)]
    public async Task CameraAndMic_Transcoded_PublishesBothTracks()
    {
        var config = new DeviceSourceConfig
        {
            Path = "live",
            VideoDeviceId = CameraId,
            AudioDeviceId = MicId,
            Transcoding = new TranscodingConfig
            {
                Video = new VideoTranscodeConfig { Codec = CodecType.H264, Width = 640, Height = -1 },
                Audio = new AudioTranscodeConfig { Codec = CodecType.AAC },
            },
        };

        var packets = await RunAsync(config, TimeSpan.FromSeconds(4));

        var video = packets.Where(p => p.Index == 0).ToList();
        var audio = packets.Where(p => p.Index == 1).ToList();
        video.Should().NotBeEmpty();
        video.Should().Contain(p => p.Key);
        audio.Should().NotBeEmpty();
        audio.Select(p => p.Timestamp).Should().BeInAscendingOrder();
    }

    /// <summary>
    /// Отмена посреди чтения сразу возвращает Read, закрытие отпускает камеру: следующее открытие проходит.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task Camera_CancelDuringRead_ReleasesDevice()
    {
        LoadFFmpeg();
        var builder = Host.CreateApplicationBuilder();
        builder.UseCodecServices();
        builder.UseCaptureDevices();
        using var host = builder.Build();
        var devices = host.Services.GetRequiredService<ICaptureDeviceService>();
        var ct = TestContext.Current.CancellationToken;

        for (int i = 0; i < 5; i++)
        {
            using var session = await devices.OpenVideoAsync(CameraId, VideoModeRequest.Auto, ct);
            session.Should().NotBeNull();
            using var cts = new CancellationTokenSource();
            var reading = Task.Factory.StartNew(() =>
            {
                while (true)
                    session!.Read(cts.Token);
            }, TaskCreationOptions.LongRunning);

            await Task.Delay(200 + i * 17, ct);
            var cancelled = System.Diagnostics.Stopwatch.StartNew();
            await cts.CancelAsync();
            var act = () => reading.WaitAsync(TimeSpan.FromSeconds(1), ct);
            await act.Should().ThrowAsync<OperationCanceledException>();
            cancelled.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        }

        var snapshot = await devices.GetSnapshotAsync(CameraId, VideoModeRequest.Auto, ct);
        snapshot!.Jpeg.Should().NotBeEmpty();
    }

    /// <summary>
    /// Частые старт/стоп источника: каждый раз камера открывается заново и отдаёт кадры.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task Camera_RestartedSource_Reconnects()
    {
        var config = new DeviceSourceConfig { Path = "live", VideoDeviceId = CameraId };
        for (int i = 0; i < 3; i++)
        {
            var packets = await RunAsync(config, TimeSpan.FromSeconds(1.5));
            packets.Should().NotBeEmpty($"запуск {i + 1}");
        }
    }

    private static async Task<List<(int Index, bool Key, TimeSpan Timestamp)>> RunAsync(DeviceSourceConfig config, TimeSpan duration)
    {
        LoadFFmpeg();
        var builder = Host.CreateApplicationBuilder();
        builder.UseCodecServices();
        builder.UseCaptureDevices();
        using var host = builder.Build();

        var channel = new CollectingChannel();
        await using (var source = new DeviceSource(config,
                         host.Services.GetRequiredService<ICaptureDeviceService>(),
                         host.Services.GetRequiredService<IEncoderBuilder>(),
                         host.Services.GetRequiredService<ILoggerFactory>()))
        {
            await ((IMediaProducer)source).StartAsync(channel, TestContext.Current.CancellationToken);
            await Task.Delay(duration, TestContext.Current.CancellationToken);
        }

        channel.Tracks.Should().NotBeNull("источник должен подключиться");
        return [.. channel.Packets];
    }

    private static void LoadFFmpeg()
    {
        ffmpeg.RootPath = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native");
        DynamicallyLoadedBindings.Initialize();
    }

    private sealed class CollectingChannel : IPublishingChannel
    {
        public IReadOnlyList<MediaTrack>? Tracks;
        public readonly ConcurrentQueue<(int Index, bool Key, TimeSpan Timestamp)> Packets = new();

        public void InitializeTracks(IReadOnlyList<MediaTrack> tracks) => Tracks = tracks;

        public void Publish(PooledMediaPacket packet)
        {
            Packets.Enqueue((packet.StreamIndex, packet.IsKeyPacket, packet.Timestamp));
            packet.ReleaseReference();
        }
    }
}
