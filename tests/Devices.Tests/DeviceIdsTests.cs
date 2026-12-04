using FluentAssertions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Devices;

namespace Devices.Tests;

public class DeviceIdsTests
{
    private const string CameraPath =
        @"\\?\usb#vid_046d&pid_0825&mi_00#7&1a2b3c4d&0&0000#{e5323777-f976-4f5b-9b55-b94699c46e44}\global";

    [Fact]
    public void Create_IsStableAndCaseInsensitive()
    {
        var a = DeviceIds.Create(CaptureDeviceType.Video, CameraPath);
        var b = DeviceIds.Create(CaptureDeviceType.Video, CameraPath.ToUpperInvariant());

        a.Should().Be(b);
        a.Should().MatchRegex("^video-[0-9a-f]{16}$");
    }

    [Fact]
    public void Create_DifferentPathsOrTypes_GiveDifferentIds()
    {
        DeviceIds.Create(CaptureDeviceType.Video, CameraPath)
            .Should().NotBe(DeviceIds.Create(CaptureDeviceType.Video, CameraPath + "2"));
        DeviceIds.Create(CaptureDeviceType.Audio, CameraPath).Should().StartWith("audio-");
    }
}
