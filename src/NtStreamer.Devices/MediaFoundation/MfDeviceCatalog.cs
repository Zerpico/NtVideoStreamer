using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Models.Devices;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

[SupportedOSPlatform("windows")]
internal static class MfDeviceCatalog
{
    public static CaptureDeviceDetails GetDetails(CaptureDeviceInfo device)
    {
        using var reader = MfReader.TryOpen(device);
        if (reader is null) return new CaptureDeviceDetails(device, [], []);
        return device.Type == CaptureDeviceType.Video
            ? new(device, CapabilityGrouping.GroupVideo(MfMediaTypes.ReadVideoModes(reader)), [])
            : new(device, [], CapabilityGrouping.GroupAudio(MfMediaTypes.ReadAudioModes(reader)));
    }

    public static IReadOnlyList<CaptureDeviceInfo> Enumerate(CaptureDeviceType type, ILogger logger)
    {
        var devices = new List<CaptureDeviceInfo>();
        using var collection = type == CaptureDeviceType.Video
            ? MediaFactory.MFEnumVideoDeviceSources() : MediaFactory.MFEnumAudioDeviceSources();
        foreach (var activate in collection)
        {
            try
            {
                string name = activate.GetString(CaptureDeviceAttributeKeys.FriendlyName);
                string path = activate.GetString(MfReader.SystemPathKey(type));
                devices.Add(new(DeviceIds.Create(type, path), name, type, CaptureBackend.MediaFoundation, path));
            }
            catch (SharpGenException ex)
            {
                logger.LogWarning(ex, "Skipping {Type} capture device without name or path", type);
            }
        }
        return devices;
    }
}
