using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Devices;

namespace Devices.Tests;

public class CaptureDeviceServiceTests
{
    private sealed class FakeBackend(params CaptureDeviceInfo[] devices) : ICaptureDeviceBackend
    {
        public int EnumerateCalls;
        public int DetailsCalls;
        public Exception? DetailsError;
        public Func<CancellationToken, Task>? BeforeCapture;

        public CaptureBackend Backend => CaptureBackend.MediaFoundation;

        public Task<IReadOnlyList<CaptureDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken)
        {
            EnumerateCalls++;
            return Task.FromResult<IReadOnlyList<CaptureDeviceInfo>>(devices);
        }

        public Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken cancellationToken)
        {
            DetailsCalls++;
            if (DetailsError is not null)
            {
                throw DetailsError;
            }

            return Task.FromResult(new CaptureDeviceDetails(device, [], [new AudioCapability(SampleRate.Hz48000, 2, CodecType.PCM_F32LE)]));
        }

        public int CaptureCalls;

        public async Task<CapturedFrame> CaptureFrameAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref CaptureCalls);
            if (BeforeCapture is { } before)
                await before(cancellationToken);

            return new CapturedFrame(4, 2, VideoFormat.Compressed(CodecType.MJPEG), 0, [0xFF, 0xD8, 0xFF, 0xD9]);
        }

        public Task<IVideoCaptureSession> OpenVideoAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IAudioCaptureSession> OpenAudioAsync(CaptureDeviceInfo device, AudioCapability mode, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class PassthroughEncoder : IJpegFrameEncoder
    {
        public byte[] Encode(CapturedFrame frame) => frame.Data;
    }

    private static CaptureDeviceService Create(params ICaptureDeviceBackend[] backends) =>
        new(backends, new PassthroughEncoder(), NullLogger<CaptureDeviceService>.Instance);

    private static readonly CaptureDeviceInfo Mic = new("audio-0011223344556677", "Mic", CaptureDeviceType.Audio, CaptureBackend.MediaFoundation, "mic");
    private static readonly CaptureDeviceInfo Cam = new("video-0011223344556677", "Cam", CaptureDeviceType.Video, CaptureBackend.MediaFoundation, "cam");

    [Fact]
    public async Task GetDevices_ListsVideoFirstAndCaches()
    {
        var backend = new FakeBackend(Mic, Cam);
        await using var service = Create(backend);

        var first = await service.GetDevicesAsync(TestContext.Current.CancellationToken);
        await service.GetDevicesAsync(TestContext.Current.CancellationToken);

        first.Select(d => d.Id).Should().Equal(Cam.Id, Mic.Id);
        backend.EnumerateCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetDetails_UnknownId_ReturnsNull()
    {
        await using var service = Create(new FakeBackend(Cam));

        var details = await service.GetDetailsAsync("video-ffffffffffffffff", TestContext.Current.CancellationToken);

        details.Should().BeNull();
    }

    [Fact]
    public async Task GetDetails_IsCached()
    {
        var backend = new FakeBackend(Mic);
        await using var service = Create(backend);

        await service.GetDetailsAsync(Mic.Id, TestContext.Current.CancellationToken);
        var details = await service.GetDetailsAsync(Mic.Id, TestContext.Current.CancellationToken);

        details!.Audio.Should().ContainSingle();
        backend.DetailsCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetDetails_BusyDevice_IsNotCached()
    {
        var backend = new FakeBackend(Cam) { DetailsError = new CaptureDeviceBusyException("busy") };
        await using var service = Create(backend);

        var act = () => service.GetDetailsAsync(Cam.Id, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<CaptureDeviceBusyException>();
        backend.DetailsError = null;
        (await service.GetDetailsAsync(Cam.Id, TestContext.Current.CancellationToken)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetSnapshot_UnknownId_ReturnsNull()
    {
        await using var service = Create(new FakeBackend(Cam));

        var snapshot = await service.GetSnapshotAsync("video-ffffffffffffffff", VideoModeRequest.Auto,
            TestContext.Current.CancellationToken);

        snapshot.Should().BeNull();
    }

    [Fact]
    public async Task GetSnapshot_AudioDevice_NotSupported()
    {
        var backend = new FakeBackend(Mic);
        await using var service = Create(backend);

        var act = () => service.GetSnapshotAsync(Mic.Id, VideoModeRequest.Auto, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<CaptureModeNotSupportedException>();
        backend.CaptureCalls.Should().Be(0);
    }

    [Fact]
    public async Task GetSnapshot_EncodesAndCaches()
    {
        var backend = new FakeBackend(Cam);
        await using var service = Create(backend);
        var ct = TestContext.Current.CancellationToken;

        var first = await service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, ct);
        var second = await service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, ct);

        first!.Jpeg.Should().Equal(0xFF, 0xD8, 0xFF, 0xD9);
        first.Width.Should().Be(4);
        second!.Jpeg.Should().BeSameAs(first.Jpeg);
        backend.CaptureCalls.Should().Be(1);
    }

    [Fact]
    public async Task Dispose_WaitsForCapture_AfterClientLeaves()
    {
        var ct = TestContext.Current.CancellationToken;
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new FakeBackend(Cam) { BeforeCapture = WaitAndCleanUp };
        await using var service = Create(backend);
        using var client = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var operation = service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, client.Token);

        // Снимок продолжает работать, даже когда его единственный клиент ушёл.
        await client.CancelAsync();
        await operation.Awaiting(t => t).Should().ThrowAsync<OperationCanceledException>();
        cleanupStarted.Task.IsCompleted.Should().BeFalse();

        Task disposal = service.DisposeAsync().AsTask();
        try
        {
            await cleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            disposal.IsCompleted.Should().BeFalse();
            Func<Task> newOperation = () => service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, ct);
            await newOperation.Should().ThrowAsync<ObjectDisposedException>();
        }
        finally
        {
            releaseCleanup.TrySetResult();
            await disposal;
        }

        async Task WaitAndCleanUp(CancellationToken token)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                cleanupStarted.TrySetResult();
                await releaseCleanup.Task.WaitAsync(ct);
            }
        }
    }
}
