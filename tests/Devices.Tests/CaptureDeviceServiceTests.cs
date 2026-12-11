using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Devices;

namespace Devices.Tests;

public class CaptureDeviceServiceTests
{
    private sealed class FakeBackend(params CaptureDeviceInfo[] devices) : IVideoCaptureBackend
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

        public Exception? OpenError;
        public Exception? CloseError;
        public int ClosedSessions;

        public async Task<IVideoCaptureSession> OpenVideoAsync(CaptureDeviceInfo device, VideoModeRequest mode, VideoCapturePurpose purpose,
            CancellationToken cancellationToken)
        {
            if (OpenError is not null) throw OpenError;
            if (purpose == VideoCapturePurpose.Snapshot)
            {
                Interlocked.Increment(ref CaptureCalls);
                if (BeforeCapture is { } before) await before(cancellationToken);
            }
            return new FakeSession(this);
        }
    }

    private sealed class FakeSession(FakeBackend backend) : IVideoCaptureSession
    {
        public int Width => 4;
        public int Height => 2;
        public VideoFormat Format => VideoFormat.Compressed(CodecType.MJPEG);
        public FrameRate FrameRate => new(30, 1);

        public CapturedFrame Read(CancellationToken cancellationToken) => new(Width, Height, Format, 0, [0xFF, 0xD8, 0xFF, 0xD9]);

        public void Dispose()
        {
            backend.ClosedSessions++;
            if (backend.CloseError is not null) throw backend.CloseError;
        }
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
    public async Task OpenVideo_Twice_Throws_UntilSessionClosed()
    {
        var backend = new FakeBackend(Cam);
        await using var service = Create(backend);
        var ct = TestContext.Current.CancellationToken;

        var session = await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, ct);
        service.IsBusy(Cam.Id).Should().BeTrue();
        var second = () => service.OpenVideoAsync(Cam.Id.ToUpperInvariant(), VideoModeRequest.Auto, ct);
        await second.Should().ThrowAsync<CaptureDeviceBusyException>().WithMessage("*'Cam'*");

        session!.Dispose();
        backend.ClosedSessions.Should().Be(1);
        service.IsBusy(Cam.Id).Should().BeFalse();
        (await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, ct))!.Dispose();
    }

    [Fact]
    public async Task Session_SecondDispose_DoesNotReleaseNewOwner()
    {
        var backend = new FakeBackend(Cam);
        await using var service = Create(backend);
        var ct = TestContext.Current.CancellationToken;

        var old = await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, ct);
        old!.Dispose();
        using var current = await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, ct);
        old.Dispose();

        service.IsBusy(Cam.Id).Should().BeTrue();
    }

    [Fact]
    public async Task FailedNativeClose_ReleasesLease()
    {
        var backend = new FakeBackend(Cam) { CloseError = new IOException() };
        await using var service = Create(backend);
        var session = await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, TestContext.Current.CancellationToken);
        Assert.Throws<IOException>(() => session!.Dispose());
        Assert.False(service.IsBusy(Cam.Id));
    }

    [Fact]
    public async Task OpenVideo_Failed_DoesNotHoldDevice()
    {
        var backend = new FakeBackend(Cam) { OpenError = new CaptureDeviceBusyException("занято другим приложением") };
        await using var service = Create(backend);

        var act = () => service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<CaptureDeviceBusyException>();
        service.IsBusy(Cam.Id).Should().BeFalse();
    }

    [Fact]
    public async Task GetSnapshot_OpenCamera_Throws_WithoutCapture()
    {
        var backend = new FakeBackend(Cam);
        await using var service = Create(backend);
        using var session = await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, TestContext.Current.CancellationToken);

        var act = () => service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<CaptureDeviceBusyException>();
        backend.CaptureCalls.Should().Be(0);
    }

    [Fact]
    public async Task OpenVideo_DuringSnapshot_WaitsForCapture()
    {
        var capturing = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var backend = new FakeBackend(Cam)
        {
            BeforeCapture = async _ =>
            {
                capturing.SetResult();
                await release.Task;
            },
        };
        await using var service = Create(backend);
        var ct = TestContext.Current.CancellationToken;

        var snapshot = service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, ct);
        await capturing.Task.WaitAsync(ct);
        var open = service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, ct);
        await Task.Delay(50, ct);
        open.IsCompleted.Should().BeFalse();

        release.SetResult();
        await snapshot;
        using var session = await open;
        service.IsBusy(Cam.Id).Should().BeTrue();
    }

    [Fact]
    public async Task GetDetails_OpenDevice_ComesFromCache_WithoutBackend()
    {
        var backend = new FakeBackend(Cam);
        var time = new FakeTimeProvider();
        await using var service = new CaptureDeviceService([backend], new PassthroughEncoder(),
            NullLogger<CaptureDeviceService>.Instance, time);
        var ct = TestContext.Current.CancellationToken;

        using var session = await service.OpenVideoAsync(Cam.Id, VideoModeRequest.Auto, ct);
        backend.DetailsCalls.Should().Be(1, "режимы читаются перед открытием");
        time.Advance(TimeSpan.FromMinutes(5));

        (await service.GetDetailsAsync(Cam.Id, ct)).Should().NotBeNull();
        backend.DetailsCalls.Should().Be(1);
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
