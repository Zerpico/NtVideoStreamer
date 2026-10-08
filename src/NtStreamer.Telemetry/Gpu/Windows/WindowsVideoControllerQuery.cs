using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Vanara.PInvoke;

namespace NtStreamer.Telemetry.Gpu.Windows;

/// <summary>
/// Инфа о видеоконтроллере, полученная через Plug and Play Configuration Manager (SetupAPI).
/// </summary>
internal sealed record WindowsVideoController(
    string Name,
    string? DriverVersion,
    uint? VendorId,
    uint? DeviceId);

/// <summary>
/// Читает инфу о видеоконтроллерах через SetupAPI/CfgMgr32 (PnP), без WMI и COM совместимо с NativeAOT.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsVideoControllerQuery
{
    private static readonly Regex PnpIdRegex = new(
        @"VEN_([0-9A-Fa-f]{4})&DEV_([0-9A-Fa-f]{4})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<WindowsVideoController> Query()
    {
        var result = new List<WindowsVideoController>();

        try
        {
            using SetupAPI.SafeHDEVINFO devices = SetupAPI.SetupDiGetClassDevs(
                SetupAPI.GUID_DEVCLASS_DISPLAY, null, default, SetupAPI.DIGCF.DIGCF_PRESENT);
            if (devices.IsInvalid)
            {
                return result;
            }

            for (uint index = 0;; index++)
            {
                var data = new SetupAPI.SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SetupAPI.SP_DEVINFO_DATA>() };

                if (!SetupAPI.SetupDiEnumDeviceInfo(devices, index, ref data))
                {
                    break;
                }

                var name = GetString(devices, data, SetupAPI.DEVPKEY_Device_FriendlyName)
                           ?? GetString(devices, data, SetupAPI.DEVPKEY_Device_DeviceDesc)
                           ?? string.Empty;

                var driverVersion = GetString(devices, data, SetupAPI.DEVPKEY_Device_DriverVersion);

                // HardwareIds список; первый, где есть PCI VEN_/DEV_
                var hardwareIds = GetStrings(devices, data, SetupAPI.DEVPKEY_Device_HardwareIds);
                var pnpId = hardwareIds?.FirstOrDefault(id => PnpIdRegex.IsMatch(id))
                            ?? hardwareIds?.FirstOrDefault();

                uint? vendorId = null;
                uint? deviceId = null;
                if (pnpId is not null)
                {
                    Match match = PnpIdRegex.Match(pnpId);
                    if (match.Success)
                    {
                        vendorId = Convert.ToUInt32(match.Groups[1].Value, 16);
                        deviceId = Convert.ToUInt32(match.Groups[2].Value, 16);
                    }
                }

                result.Add(new WindowsVideoController(name, driverVersion, vendorId, deviceId));
            }
        }
        catch
        {
            // PnP недоступен, не критично: отдаём то, что успели собрать
        }

        return result;
    }

    private static string? GetString(SetupAPI.SafeHDEVINFO devices, in SetupAPI.SP_DEVINFO_DATA data,
        SetupAPI.DEVPROPKEY key)
    {
        return SetupAPI.SetupDiGetDeviceProperty(devices, data, key, out var value) && value is string s
            ? s
            : null;
    }

    private static string[]? GetStrings(SetupAPI.SafeHDEVINFO devices, in SetupAPI.SP_DEVINFO_DATA data,
        SetupAPI.DEVPROPKEY key)
    {
        if (!SetupAPI.SetupDiGetDeviceProperty(devices, data, key, out var value))
        {
            return null;
        }

        return value switch
        {
            string[] list => list,
            string one => [one],
            _ => null
        };
    }
}
