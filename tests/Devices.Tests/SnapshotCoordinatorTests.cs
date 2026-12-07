using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Devices;

namespace Devices.Tests;

public class SnapshotCoordinatorTests
{
    private static readonly CaptureDeviceInfo Cam1 = new("video-0000000000000001", "Cam1", CaptureDeviceType.Video, CaptureBackend.MediaFoundation, "cam1");
    private static readonly CaptureDeviceInfo Cam2 = new("video-0000000000000002", "Cam2", CaptureDeviceType.Video, CaptureBackend.MediaFoundation, "cam2");
    private static readonly CaptureDeviceInfo Cam3 = new("video-0000000000000003", "Cam3", CaptureDeviceType.Video, CaptureBackend.MediaFoundation, "cam3");

    private static readonly VideoModeRequest Hd = new(1280, 720, VideoFormat.Compressed(CodecType.MJPEG));

    private readonly FakeTimeProvider _time = new();
    private int _calls;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DeviceSnapshot Jpeg() => new(new byte[4], 640, 480, TimeSpan.Zero);

    private SnapshotCoordinator Create(SnapshotCoordinator.CaptureFunc capture, SnapshotLimits? limits = null) =>
        new((d, m, ct) =>
        {
            Interlocked.Increment(ref _calls);
            return capture(d, m, ct);
        }, limits ?? new SnapshotLimits(), _time);

    private SnapshotCoordinator CreateImmediate() =>
        Create((_, _, _) => Task.FromResult(Jpeg()));

    [Fact]
    public async Task SameMode_ConcurrentRequests_ShareOneCapture()
    {
        var gate = new TaskCompletionSource<DeviceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var coordinator = Create((_, _, ct) => gate.Task.WaitAsync(ct));

        var first = coordinator.GetAsync(Cam1, Hd, Ct);
        var second = coordinator.GetAsync(Cam1, Hd with { }, Ct);
        gate.SetResult(Jpeg());

        (await second).Jpeg.Should().BeSameAs((await first).Jpeg);
        _calls.Should().Be(1);
    }

    [Fact]
    public async Task Cache_ServedWithinTtl_ThenRecaptured()
    {
        await using var coordinator = CreateImmediate();

        await coordinator.GetAsync(Cam1, Hd, Ct);
        _time.Advance(TimeSpan.FromSeconds(2));
        var cached = await coordinator.GetAsync(Cam1, Hd, Ct);

        cached.Age.Should().Be(TimeSpan.FromSeconds(2));
        _calls.Should().Be(1);

        _time.Advance(TimeSpan.FromSeconds(1));
        var fresh = await coordinator.GetAsync(Cam1, Hd, Ct);

        fresh.Age.Should().Be(TimeSpan.Zero);
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task OtherMode_DuringCapture_IsThrottled()
    {
        var gate = new TaskCompletionSource<DeviceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var coordinator = Create((_, _, ct) => gate.Task.WaitAsync(ct));

        var first = coordinator.GetAsync(Cam1, Hd, Ct);
        var act = () => coordinator.GetAsync(Cam1, VideoModeRequest.Auto, Ct);

        await act.Should().ThrowAsync<CaptureThrottledException>();
        gate.SetResult(Jpeg());
        await first;
    }

    [Fact]
    public async Task OtherMode_WithinMinInterval_IsThrottledWithRemainingTime()
    {
        await using var coordinator = CreateImmediate();

        await coordinator.GetAsync(Cam1, Hd, Ct);
        _time.Advance(TimeSpan.FromMilliseconds(400));
        var act = () => coordinator.GetAsync(Cam1, VideoModeRequest.Auto, Ct);

        (await act.Should().ThrowAsync<CaptureThrottledException>())
            .Which.RetryAfter.Should().Be(TimeSpan.FromMilliseconds(600));

        _time.Advance(TimeSpan.FromMilliseconds(600));
        await coordinator.GetAsync(Cam1, VideoModeRequest.Auto, Ct);
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task OtherDevice_IsNotAffectedByMinInterval()
    {
        await using var coordinator = CreateImmediate();

        await coordinator.GetAsync(Cam1, Hd, Ct);
        await coordinator.GetAsync(Cam2, Hd, Ct);

        _calls.Should().Be(2);
    }

    [Fact]
    public async Task MinInterval_CountsFromCaptureEnd()
    {
        var gate = new TaskCompletionSource<DeviceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var coordinator = Create((_, _, ct) => gate.Task.WaitAsync(ct));

        var first = coordinator.GetAsync(Cam1, Hd, Ct);
        _time.Advance(TimeSpan.FromSeconds(2));
        gate.SetResult(Jpeg());
        await first;

        var act = () => coordinator.GetAsync(Cam1, VideoModeRequest.Auto, Ct);
        (await act.Should().ThrowAsync<CaptureThrottledException>())
            .Which.RetryAfter.Should().Be(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task DifferentDevices_CaptureConcurrently()
    {
        var gate = new TaskCompletionSource<DeviceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var coordinator = Create((_, _, ct) => gate.Task.WaitAsync(ct));

        var pending = new[] { Cam1, Cam2, Cam3 }.Select(cam => coordinator.GetAsync(cam, Hd, Ct)).ToArray();
        gate.SetResult(Jpeg());
        await Task.WhenAll(pending);

        _calls.Should().Be(3);
    }

    [Fact]
    public async Task CancelledWaiter_DoesNotAbortCaptureForOthers()
    {
        var gate = new TaskCompletionSource<DeviceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captureToken = default;
        await using var coordinator = Create((_, _, ct) =>
        {
            captureToken = ct;
            return gate.Task.WaitAsync(ct);
        });
        using var clientCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var cancelled = coordinator.GetAsync(Cam1, Hd, clientCts.Token);
        var other = coordinator.GetAsync(Cam1, Hd, Ct);
        await clientCts.CancelAsync();

        await cancelled.Awaiting(t => t).Should().ThrowAsync<OperationCanceledException>();
        gate.SetResult(Jpeg());

        (await other).Jpeg.Should().NotBeNull();
        captureToken.IsCancellationRequested.Should().BeFalse();
        _calls.Should().Be(1);
    }

    [Fact]
    public async Task Dispose_CancelsActiveCapture()
    {
        await using var coordinator = Create(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Jpeg();
        });

        var pending = coordinator.GetAsync(Cam1, Hd, Ct);
        await coordinator.DisposeAsync();

        await pending.Awaiting(t => t).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task FailedCapture_CanBeRetriedAfterInterval()
    {
        await using var coordinator = Create((_, _, _) => _calls == 1
            ? throw new InvalidOperationException("capture failed")
            : Task.FromResult(Jpeg()));

        var failed = coordinator.GetAsync(Cam1, Hd, Ct);
        await failed.Awaiting(t => t).Should().ThrowAsync<InvalidOperationException>();
        var tooEarly = () => coordinator.GetAsync(Cam1, Hd, Ct);
        await tooEarly.Should().ThrowAsync<CaptureThrottledException>();

        _time.Advance(TimeSpan.FromSeconds(1));
        await coordinator.GetAsync(Cam1, Hd, Ct);
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task AllWaitersCancelled_CaptureStillPopulatesCache()
    {
        var gate = new TaskCompletionSource<DeviceSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var coordinator = Create((_, _, ct) => gate.Task.WaitAsync(ct));
        using var clientCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var cancelled = coordinator.GetAsync(Cam1, Hd, clientCts.Token);
        await clientCts.CancelAsync();
        await cancelled.Awaiting(t => t).Should().ThrowAsync<OperationCanceledException>();

        // Присоединяемся к тому же захвату после отмены всех предыдущих клиентов.
        var next = coordinator.GetAsync(Cam1, Hd, Ct);
        gate.SetResult(Jpeg());
        var snapshot = await next;
        var cached = await coordinator.GetAsync(Cam1, Hd, Ct);

        cached.Jpeg.Should().BeSameAs(snapshot.Jpeg);
        _calls.Should().Be(1);
    }

    [Fact]
    public async Task BusyDevice_IsNotReopenedWithinInterval()
    {
        await using var coordinator = Create((_, _, _) => throw new CaptureDeviceBusyException("busy"));

        var act = () => coordinator.GetAsync(Cam1, Hd, Ct);

        await act.Should().ThrowAsync<CaptureDeviceBusyException>();
        await act.Should().ThrowAsync<CaptureThrottledException>();
        _calls.Should().Be(1);

        _time.Advance(TimeSpan.FromSeconds(1));
        await act.Should().ThrowAsync<CaptureDeviceBusyException>();
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task OtherMode_AfterInterval_ReplacesCachedSnapshot()
    {
        await using var coordinator = CreateImmediate();

        await coordinator.GetAsync(Cam1, Hd, Ct);
        _time.Advance(TimeSpan.FromSeconds(1));
        await coordinator.GetAsync(Cam1, VideoModeRequest.Auto, Ct);
        _time.Advance(TimeSpan.FromSeconds(1));
        await coordinator.GetAsync(Cam1, Hd, Ct);

        _calls.Should().Be(3);
    }

    [Fact]
    public async Task HungCapture_TimesOut()
    {
        using var started = new SemaphoreSlim(0);
        await using var coordinator = Create(async (_, _, ct) =>
        {
            started.Release();
            await Task.Delay(Timeout.Infinite, ct);
            return Jpeg();
        });

        Func<Task> pending = () => coordinator.GetAsync(Cam1, Hd, Ct);
        var first = pending();
        await started.WaitAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(5));
        await first.Awaiting(t => t).Should().ThrowAsync<TimeoutException>();

        // Зависший захват отпустил устройство: после интервала его снова можно открыть.
        _time.Advance(TimeSpan.FromSeconds(1));
        var second = pending();
        await started.WaitAsync(Ct);
        _time.Advance(TimeSpan.FromSeconds(5));
        await second.Awaiting(t => t).Should().ThrowAsync<TimeoutException>();
        _calls.Should().Be(2);
    }

    [Fact]
    public async Task DifferentFormats_DoNotShareCachedSnapshot()
    {
        await using var coordinator = CreateImmediate();
        await coordinator.GetAsync(Cam1, Hd, Ct);
        _time.Advance(TimeSpan.FromSeconds(1));

        var raw = Hd with { Format = VideoFormat.Raw(FramePixelFormat.YUYV422) };
        await coordinator.GetAsync(Cam1, raw, Ct);

        _calls.Should().Be(2);
    }
}
