using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using static NtStreamer.Devices.Linux.V4l2Native;

namespace NtStreamer.Devices.Linux;

internal sealed class V4l2Backend : IVideoCaptureBackend
{
    public CaptureBackend Backend => CaptureBackend.V4l2;
    private static readonly Dictionary<uint, VideoFormat> Formats = new()
    {
        [BinaryPrimitives.ReadUInt32LittleEndian("MJPG"u8)] = VideoFormat.Compressed(CodecType.MJPEG),
        [BinaryPrimitives.ReadUInt32LittleEndian("YUYV"u8)] = VideoFormat.Raw(FramePixelFormat.YUYV422),
        [BinaryPrimitives.ReadUInt32LittleEndian("UYVY"u8)] = VideoFormat.Raw(FramePixelFormat.UYVY422),
        [BinaryPrimitives.ReadUInt32LittleEndian("RGB3"u8)] = VideoFormat.Raw(FramePixelFormat.RGB24),
        [BinaryPrimitives.ReadUInt32LittleEndian("BGR3"u8)] = VideoFormat.Raw(FramePixelFormat.BGR24),
    };

    public Task<IReadOnlyList<CaptureDeviceInfo>> EnumerateAsync(CancellationToken ct)
    {
        List<CaptureDeviceInfo> result = [];
        const string sys = "/sys/class/video4linux";
        if (Directory.Exists(sys)) foreach (var node in Directory.EnumerateDirectories(sys, "video*"))
        {
            ct.ThrowIfCancellationRequested();
            string dev = "/dev/" + Path.GetFileName(node);
            try
            {
                using var fd = Open(dev);
                Capability cap = default;
                if (Call(fd, 0, ref cap, 2) != 0) continue;
                uint caps = (cap.Caps & 0x80000000) != 0 ? cap.DeviceCaps : cap.Caps;
                if ((caps & 0x04000001) != 0x04000001) continue; // STREAMING + VIDEO_CAPTURE
                var link = LinuxDevice.StableLink("/dev/v4l", dev);
                result.Add(new(DeviceIds.Create(CaptureDeviceType.Video, link ?? dev), File.ReadAllText(node + "/name").Trim(), CaptureDeviceType.Video, Backend, link ?? dev));
            }
            catch (Exception ex) when (ex is IOException or CaptureDeviceBusyException or UnauthorizedAccessException) { continue; }
        }
        return Task.FromResult<IReadOnlyList<CaptureDeviceInfo>>(result);
    }

    private static bool Next<T>(SafeFileHandle fd, uint nr, ref T data) where T : unmanaged
    {
        int error = Call(fd, nr, ref data);
        if (error == 22) return false;
        if (error != 0) throw LinuxDevice.Error($"V4L2 enum {nr}", error);
        return true;
    }

    private static List<VideoMode> Modes(SafeFileHandle fd, CancellationToken ct)
    {
        List<VideoMode> modes = [];
        for (uint f = 0; ; f++)
        {
            var fmt = new FmtDesc { Index = f, Type = Capture };
            if (!Next(fd, 2, ref fmt)) break;
            if (!Formats.TryGetValue(fmt.Fourcc, out var format)) continue;
            for (uint s = 0; ; s++)
            {
                ct.ThrowIfCancellationRequested();
                var size = new FrameSize { Index = s, Fourcc = fmt.Fourcc };
                if (!Next(fd, 74, ref size)) break;
                if (size.Type != 1) continue; // Discrete UVC modes only
                for (uint i = 0; ; i++)
                {
                    var fps = new Interval { Index = i, Fourcc = fmt.Fourcc, Width = size.Width, Height = size.Height };
                    if (!Next(fd, 75, ref fps)) break;
                    if (fps.Type == 1 && fps.Num > 0 && fps.Den > 0)
                        modes.Add(new((int)size.Width, (int)size.Height, format, new((int)fps.Den, (int)fps.Num)));
                }
            }
        }
        return modes;
    }
    public Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken ct)
    {
        using var fd = Open(device.SystemPath);
        return Task.FromResult(new CaptureDeviceDetails(device, CapabilityGrouping.GroupVideo(Modes(fd, ct)), []));
    }
    public Task<IVideoCaptureSession> OpenVideoAsync(CaptureDeviceInfo device, VideoModeRequest request, VideoCapturePurpose purpose, CancellationToken ct)
    {
        var fd = Open(device.SystemPath);
        try
        {
            var modes = Modes(fd, ct);
            int i = purpose == VideoCapturePurpose.Snapshot ? CapabilityGrouping.PickMode(modes, request) : CapabilityGrouping.PickStreamMode(modes, request);
            if (i < 0) throw new CaptureModeNotSupportedException($"{device.Name}: {request}");
            var mode = modes[i];
            var fourcc = Formats.First(kv => kv.Value == mode.Format).Key;
            return Task.FromResult<IVideoCaptureSession>(new V4l2Session(fd, mode, fourcc));
        }
        catch { fd.Dispose(); throw; }
    }
}
