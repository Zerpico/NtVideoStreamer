using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Devices;

namespace Devices.Tests;

public class CaptureDeviceServiceTests
{
    private sealed class FakeBackend(params CaptureDeviceInfo[] devices) : ICaptureDeviceBackend
    {
        public int EnumerateCalls;
        public int DetailsCalls;
        public Exception? DetailsError;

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

        public Task<CapturedFrame> CaptureFrameAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref CaptureCalls);
            return Task.FromResult(new CapturedFrame(4, 2, VideoFormat.Compressed(CodecType.MJPEG), 0, [0xFF, 0xD8, 0xFF, 0xD9]));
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
        using var service = Create(backend);

        var first = await service.GetDevicesAsync(TestContext.Current.CancellationToken);
        await service.GetDevicesAsync(TestContext.Current.CancellationToken);

        first.Select(d => d.Id).Should().Equal(Cam.Id, Mic.Id);
        backend.EnumerateCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetDetails_UnknownId_ReturnsNull()
    {
        using var service = Create(new FakeBackend(Cam));

        var details = await service.GetDetailsAsync("video-ffffffffffffffff", TestContext.Current.CancellationToken);

        details.Should().BeNull();
    }

    [Fact]
    public async Task GetDetails_IsCached()
    {
        var backend = new FakeBackend(Mic);
        using var service = Create(backend);

        await service.GetDetailsAsync(Mic.Id, TestContext.Current.CancellationToken);
        var details = await service.GetDetailsAsync(Mic.Id, TestContext.Current.CancellationToken);

        details!.Audio.Should().ContainSingle();
        backend.DetailsCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetDetails_BusyDevice_IsNotCached()
    {
        var backend = new FakeBackend(Cam) { DetailsError = new CaptureDeviceBusyException("busy") };
        using var service = Create(backend);

        var act = () => service.GetDetailsAsync(Cam.Id, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<CaptureDeviceBusyException>();
        backend.DetailsError = null;
        (await service.GetDetailsAsync(Cam.Id, TestContext.Current.CancellationToken)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetSnapshot_UnknownId_ReturnsNull()
    {
        using var service = Create(new FakeBackend(Cam));

        var snapshot = await service.GetSnapshotAsync("video-ffffffffffffffff", VideoModeRequest.Auto,
            TestContext.Current.CancellationToken);

        snapshot.Should().BeNull();
    }

    [Fact]
    public async Task GetSnapshot_AudioDevice_NotSupported()
    {
        var backend = new FakeBackend(Mic);
        using var service = Create(backend);

        var act = () => service.GetSnapshotAsync(Mic.Id, VideoModeRequest.Auto, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<CaptureModeNotSupportedException>();
        backend.CaptureCalls.Should().Be(0);
    }

    [Fact]
    public async Task GetSnapshot_EncodesAndCaches()
    {
        var backend = new FakeBackend(Cam);
        using var service = Create(backend);
        var ct = TestContext.Current.CancellationToken;

        var first = await service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, ct);
        var second = await service.GetSnapshotAsync(Cam.Id, VideoModeRequest.Auto, ct);

        first!.Jpeg.Should().Equal(0xFF, 0xD8, 0xFF, 0xD9);
        first.Width.Should().Be(4);
        second!.Jpeg.Should().BeSameAs(first.Jpeg);
        backend.CaptureCalls.Should().Be(1);
    }
}
