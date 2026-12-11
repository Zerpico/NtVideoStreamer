using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Application.Devices;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Sources.Device;

namespace Sources.Tests;

/// <summary> Переподключение и выбор режима на фейковой камере: MJPEG passthrough, FFmpeg не нужен </summary>
public class DeviceSourceTests
{
    private const string CameraId = "video-test";
    private const string MicId = "audio-test";
    private static readonly VideoFormat Mjpeg = VideoFormat.Compressed(CodecType.MJPEG);
    private static readonly AudioCapability MicMode = new(SampleRate.Hz48000, 1, CodecType.PCM_F32LE);
    private static readonly TranscodingConfig AudioTranscoding = new() { Audio = new AudioTranscodeConfig() };

    [Fact]
    public async Task WaitsForDevice_ThenPublishes()
    {
        var devices = new FakeDevices { Unplugged = true };
        var channel = new FakeChannel();
        await using var source = Create(devices);

        await ((IMediaProducer)source).StartAsync(channel, TestContext.Current.CancellationToken);
        await WaitAsync(() => devices.Opened.Count >= 4);
        channel.Tracks.Should().BeNull("до подключения треков нет");

        devices.Unplugged = false;
        await WaitAsync(() => channel.Timestamps.Count >= 5);

        channel.Tracks.Should().ContainSingle().Which.CodecType.Should().Be(CodecType.MJPEG);
        devices.Opened.Should().HaveCountGreaterThan(1);
    }

    [Fact]
    public async Task Reconnect_KeepsModeAndTimelineMonotonic()
    {
        var devices = new FakeDevices { FramesPerSession = 5 };
        var channel = new FakeChannel();
        await using var source = Create(devices);

        await ((IMediaProducer)source).StartAsync(channel, TestContext.Current.CancellationToken);
        await WaitAsync(() => devices.Opened.Count >= 2 && channel.Timestamps.Count >= 8);
        await ((IMediaProducer)source).StopAsync(TestContext.Current.CancellationToken);

        channel.InitializeCalls.Should().Be(1);
        devices.Opened.Skip(1).Should().AllBeEquivalentTo(new VideoModeRequest(1280, 720, Mjpeg, 30));
        var timestamps = channel.Timestamps.ToArray();
        timestamps.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task BusyMicrophone_StopsAfterThreeAttempts_ReleasesCameraEachTime()
    {
        var devices = new FakeDevices { BusyMic = true };
        var channel = new FakeChannel();
        var config = Config();
        config.AudioDeviceId = MicId;
        config.AudioMode = MicMode;
        config.Transcoding = AudioTranscoding;
        await using var source = new DeviceSource(config, devices, new NoEncoders(), NullLoggerFactory.Instance);
        await ((IMediaProducer)source).StartAsync(channel, TestContext.Current.CancellationToken);
        var stopped = await channel.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        Assert.Equal("busy", stopped.Problem?.Code);
        Assert.Null(stopped.NextAttemptAt);
        Assert.Equal(2, channel.Statuses.Count(s => s.Phase == ChannelPhase.Reconnecting && s.NextAttemptAt.HasValue));
        Assert.Equal(3, devices.Opened.Count);
        Assert.Equal(3, devices.Closed);
        Assert.Null(channel.Tracks);
    }

    [Fact]
    public async Task FirstReadFails_ReopensAndPublishes()
    {
        var devices = new FakeDevices { FramesPerSession = 0 };
        var channel = new FakeChannel();
        await using var source = Create(devices);
        await ((IMediaProducer)source).StartAsync(channel, TestContext.Current.CancellationToken);
        await WaitAsync(() => devices.Closed > 0);
        devices.FramesPerSession = int.MaxValue;
        await WaitAsync(() => !channel.Timestamps.IsEmpty);
        Assert.True(devices.Opened.Count >= 2);
    }

    [Fact]
    public async Task StopDuringBlockedRead_ClosesWithoutReopening()
    {
        var devices = new FakeDevices { BlockRead = true };
        await using var source = Create(devices);
        await ((IMediaProducer)source).StartAsync(new FakeChannel(), TestContext.Current.CancellationToken);
        await devices.Reading.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await ((IMediaProducer)source).StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        Assert.Single(devices.Opened);
        Assert.Equal(1, devices.Closed);
    }

    [Fact]
    public async Task AutoMode_WithoutTranscoding_PicksBestCompressed()
    {
        var devices = new FakeDevices
        {
            Modes =
            [
                new VideoCapability(1920, 1080, VideoFormat.Raw(FramePixelFormat.NV12), [new FrameRate(30, 1)]),
                new VideoCapability(1280, 720, Mjpeg, [new FrameRate(30, 1)]),
                new VideoCapability(1280, 720, VideoFormat.Compressed(CodecType.H264), [new FrameRate(30, 1)]),
                new VideoCapability(640, 480, VideoFormat.Compressed(CodecType.H264), [new FrameRate(60, 1)]),
            ],
        };
        var channel = new FakeChannel();
        await using var source = Create(devices);

        await ((IMediaProducer)source).StartAsync(channel, TestContext.Current.CancellationToken);
        await WaitAsync(() => !devices.Opened.IsEmpty);

        devices.Opened.First().Should().Be(new VideoModeRequest(1280, 720, VideoFormat.Compressed(CodecType.H264), 30));
    }

    [Fact]
    public void RawMode_WithoutTranscoding_Throws()
    {
        var config = Config();
        config.VideoMode = new DeviceVideoMode { Width = 640, Height = 480, PixelFormat = FramePixelFormat.NV12 };

        var create = () => new DeviceSource(config, new FakeDevices(), new NoEncoders(), NullLoggerFactory.Instance);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Microphone_WithoutTranscoding_Throws()
    {
        var config = Config();
        config.AudioDeviceId = "audio-test";

        var create = () => new DeviceSource(config, new FakeDevices(), new NoEncoders(), NullLoggerFactory.Instance);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Validator_AcceptsExistingDevicesAndModes()
    {
        var config = Config();
        config.VideoMode = new DeviceVideoMode { Width = 1280, Height = 720, Codec = CodecType.MJPEG, Fps = 30 };
        config.AudioDeviceId = MicId;
        config.AudioMode = MicMode;
        config.Transcoding = AudioTranscoding;

        var problem = await DeviceSourceValidator.ValidateAsync(config, new FakeDevices(), TestContext.Current.CancellationToken);

        problem.Should().BeNull();
    }

    [Fact]
    public async Task Validator_MissingDevice_IsNotFound()
    {
        var config = Config();
        config.VideoDeviceId = "video-gone";

        var problem = await DeviceSourceValidator.ValidateAsync(config, new FakeDevices(), TestContext.Current.CancellationToken);

        problem.Should().NotBeNull();
        problem!.DeviceMissing.Should().BeTrue();
    }

    [Theory]
    [InlineData("wrong-type")]
    [InlineData("missing-video-mode")]
    [InlineData("missing-audio-mode")]
    [InlineData("raw-without-transcoding")]
    [InlineData("mic-without-transcoding")]
    public async Task Validator_BadConfig_IsBadRequest(string kind)
    {
        var config = Config();
        switch (kind)
        {
            case "wrong-type":
                config.VideoDeviceId = MicId;
                break;
            case "missing-video-mode":
                config.VideoMode = new DeviceVideoMode { Width = 1920, Height = 1080 };
                break;
            case "missing-audio-mode":
                config.AudioDeviceId = MicId;
                config.AudioMode = MicMode with { Channels = 2 };
                config.Transcoding = AudioTranscoding;
                break;
            case "raw-without-transcoding":
                config.VideoMode = new DeviceVideoMode { PixelFormat = FramePixelFormat.NV12 };
                break;
            case "mic-without-transcoding":
                config.AudioDeviceId = MicId;
                break;
        }

        var problem = await DeviceSourceValidator.ValidateAsync(config, new FakeDevices(), TestContext.Current.CancellationToken);

        problem.Should().NotBeNull();
        problem!.DeviceMissing.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, true, false)]
    public async Task Validator_ChecksPassthroughWithinRequestedModes(bool restrictSize, bool transcode, bool rawOnly, bool valid)
    {
        List<VideoCapability> modes = [new(1280, 720, VideoFormat.Raw(FramePixelFormat.YUYV422), [new(30, 1)])];
        if (!rawOnly)
            modes.Add(new(1920, 1080, Mjpeg, [new(30, 1)]));
        var config = Config();
        config.VideoMode = restrictSize ? new() { Width = 1280, Height = 720 } : null;
        config.Transcoding = transcode ? new() { Video = new() } : null;

        var problem = await DeviceSourceValidator.ValidateAsync(config, new FakeDevices { Modes = modes }, TestContext.Current.CancellationToken);

        if (valid) problem.Should().BeNull();
        else problem!.Message.Should().Contain("перекодирование");
    }

    private static DeviceSourceConfig Config() => new() { Path = "cam", VideoDeviceId = CameraId };

    private static DeviceSource Create(FakeDevices devices) =>
        new(Config(), devices, new NoEncoders(), NullLoggerFactory.Instance);

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "условие не выполнилось за 10 с");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private sealed class FakeChannel : IPublishingChannel
    {
        public IReadOnlyList<MediaTrack>? Tracks;
        public int InitializeCalls;
        public readonly ConcurrentQueue<ChannelStatus> Statuses = new();
        public readonly TaskCompletionSource<ChannelStatus> Stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ReportStatus(ChannelStatus status)
        {
            Statuses.Enqueue(status);
            if (status.Phase == ChannelPhase.Stopped) Stopped.TrySetResult(status);
        }
        public readonly ConcurrentQueue<TimeSpan> Timestamps = new();

        public void InitializeTracks(IReadOnlyList<MediaTrack> tracks)
        {
            InitializeCalls++;
            Tracks = tracks;
        }

        public void Publish(PooledMediaPacket packet)
        {
            Timestamps.Enqueue(packet.Timestamp);
            packet.ReleaseReference();
        }
    }

    private sealed class FakeDevices : ICaptureDeviceService
    {
        public volatile bool Unplugged;
        public int FramesPerSession = int.MaxValue;
        public int Closed;
        public bool BlockRead;
        public bool BusyMic;
        public readonly TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<VideoCapability> Modes = [new VideoCapability(1280, 720, Mjpeg, [new FrameRate(30, 1)])];
        public readonly ConcurrentQueue<VideoModeRequest> Opened = new();

        private static readonly CaptureDeviceInfo Camera =
            new(CameraId, "Test camera", CaptureDeviceType.Video, CaptureBackend.MediaFoundation, "test");

        private static readonly CaptureDeviceInfo Microphone =
            new(MicId, "Test mic", CaptureDeviceType.Audio, CaptureBackend.MediaFoundation, "test-mic");

        public Task<IReadOnlyList<CaptureDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CaptureDeviceInfo>>([Camera, Microphone]);

        public Task<CaptureDeviceDetails?> GetDetailsAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult<CaptureDeviceDetails?>(id == MicId
                ? new CaptureDeviceDetails(Microphone, [], [MicMode])
                : new CaptureDeviceDetails(Camera, Modes, []));

        public Task<DeviceSnapshot?> GetSnapshotAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public bool IsBusy(string id) => false;

        public Task<IVideoCaptureSession?> OpenVideoAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken)
        {
            Opened.Enqueue(mode);
            if (Unplugged)
                throw new CaptureDeviceNotFoundException("Устройство отключено.");

            var picked = Modes.First(m => m.Format == mode.Format
                                          && (mode.Width is null || m.Width == mode.Width)
                                          && (mode.Height is null || m.Height == mode.Height));
            return Task.FromResult<IVideoCaptureSession?>(new FakeSession(this, picked, FramesPerSession));
        }

        public Task<IAudioCaptureSession?> OpenAudioAsync(string id, AudioCapability mode, CancellationToken cancellationToken) =>
            BusyMic ? throw CaptureDeviceBusyException.InUse(id) : throw new NotSupportedException();
    }

    /// <summary> Метки драйвера каждой сессии начинаются с нуля, как у настоящей камеры после переподключения </summary>
    private sealed class FakeSession(FakeDevices owner, VideoCapability mode, int frames) : IVideoCaptureSession
    {
        private int _read;

        public int Width => mode.Width;
        public int Height => mode.Height;
        public VideoFormat Format => mode.Format;
        public FrameRate FrameRate => mode.FrameRates[0];

        public CapturedFrame Read(CancellationToken cancellationToken)
        {
            owner.Reading.TrySetResult();
            if (owner.BlockRead) cancellationToken.WaitHandle.WaitOne();
            if (_read == frames)
                throw new CaptureStreamException("Поток прерван.");

            cancellationToken.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(10));
            cancellationToken.ThrowIfCancellationRequested();
            var timestamp = TimeSpan.FromSeconds(_read++ / FrameRate.Value);
            return new CapturedFrame(Width, Height, Format, 0, [0xFF, 0xD8, 0xFF, 0xD9], timestamp);
        }

        public void Dispose()
        {
            Interlocked.Increment(ref owner.Closed);
        }
    }

    private sealed class NoEncoders : IEncoderBuilder
    {
        public IAudioEncoder CreateAudioEncoder(CodecType codecType, SampleRate sampleRate, int channels, int? bitrate) =>
            throw new NotSupportedException();

        public IVideoEncoder CreateVideoEncoder(CodecType codecType, int width, int height, double fps, bool globalHeader = false,
            int? bitrate = null, int? maxBitrate = null, int? quality = null) =>
            throw new NotSupportedException();
    }
}
