using System.Runtime.Versioning;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

[SupportedOSPlatform("windows")]
internal sealed class MfVideoSession(MfReader reader, CaptureDeviceInfo device, VideoMode mode) : IVideoCaptureSession
{
    public int Width => mode.Width;
    public int Height => mode.Height;
    public Core.Models.Devices.VideoFormat Format => mode.Format;
    public FrameRate FrameRate => mode.FrameRate;

    public CapturedFrame Read(CancellationToken ct)
    {
        using var sample = reader.Read(ct, out long timestamp);
        using var type = reader.CurrentType();
        if (!MfMediaTypes.TryReadVideoMode(type, out var current))
            throw new CaptureModeNotSupportedException($"Устройство '{device.Name}' отдало кадр без размера или формата.");

        int stride = type.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out uint s).Success ? unchecked((int)s) : 0;
        bool isKey = current.Format.Kind == VideoFormatKind.Raw || current.Format.Codec == CodecType.MJPEG
            || (sample.GetUInt32(SampleAttributeKeys.CleanPoint, out uint clean).Success && clean != 0);
        return new CapturedFrame(current.Width, current.Height, current.Format, stride, MfReader.CopyData(sample),
            TimeSpan.FromTicks(timestamp), isKey);
    }

    public void Dispose() => reader.Dispose();
}
