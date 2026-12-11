using System.ComponentModel;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices.Linux;

internal static class LinuxDevice
{
    // Prefer a serial-number link, then a physical port. Keep the link rather than its
    // target: the kernel may assign a different video or sound card number on replug.
    public static string? StableLink(string directory, string target)
    {
        foreach (var group in new[] { "by-id", "by-path" })
        {
            var dir = Path.Combine(directory, group);
            if (!Directory.Exists(dir)) continue;
            foreach (var link in Directory.EnumerateFiles(dir).Order(StringComparer.Ordinal))
                if (File.ResolveLinkTarget(link, false)?.FullName == target) return link;
        }
        return null;
    }

    public static Exception Error(string operation, int errno)
    {
        var message = $"{operation}: {new Win32Exception(errno).Message}";
        return errno switch
        {
            16 => new CaptureDeviceBusyException(message),
            2 or 6 or 19 => new CaptureDeviceNotFoundException(message),
            1 or 13 => new UnauthorizedAccessException(message),
            22 => new CaptureModeNotSupportedException(message),
            _ => new CaptureStreamException(message)
        };
    }
}
