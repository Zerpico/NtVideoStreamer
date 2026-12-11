using System.Security.Cryptography;
using System.Text;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Идентификатор устройства для API: тип + короткий хэш системного пути. Системные пути длинные и
/// содержат символы, неудобные в URL (<c>\\?\usb#vid_046d...</c>), а хэш стабилен между перезапусками,
/// пока устройство сидит в том же порту.
/// </summary>
internal static class DeviceIds
{
    public static string Create(CaptureDeviceType type, string systemPath)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(systemPath.Trim().ToLowerInvariant()));
        string prefix = type == CaptureDeviceType.Video ? "video" : "audio";
        return $"{prefix}-{Convert.ToHexStringLower(hash.AsSpan(0, 8))}";
    }
}
