using System.Management;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace NtStreamer.Telemetry.Gpu.Windows;

internal sealed record WmiVideoController(
    string Name,
    string? DriverVersion,
    uint? VendorId,
    uint? DeviceId);

/// <summary>
/// Берём из WMI только то, чего нет в DXGI: версию драйвера.
/// Win32_VideoController.AdapterRAM не используем: там 32-битное поле,
/// оно обрезает VRAM до 4 ГБ.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WmiGpuInfo
{
    private static readonly Regex PnpIdRegex = new(
        @"VEN_([0-9A-Fa-f]{4})&DEV_([0-9A-Fa-f]{4})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<WmiVideoController> Query()
    {
        var result = new List<WmiVideoController>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DriverVersion, PNPDeviceID FROM Win32_VideoController");

            foreach (var item in searcher.Get())
            {
                var name = item["Name"]?.ToString() ?? string.Empty;
                var driverVersion = item["DriverVersion"]?.ToString();
                var pnpId = item["PNPDeviceID"]?.ToString();

                uint? vendorId = null;
                uint? deviceId = null;
                var match = pnpId is null ? Match.Empty : PnpIdRegex.Match(pnpId);
                if (match.Success)
                {
                    vendorId = Convert.ToUInt32(match.Groups[1].Value, 16);
                    deviceId = Convert.ToUInt32(match.Groups[2].Value, 16);
                }

                result.Add(new WmiVideoController(name, driverVersion, vendorId, deviceId));
            }
        }
        catch
        {
            // WMI недоступен, не критично: отдаём пустой список.
        }

        return result;
    }
}
