using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Vanara.PInvoke;

namespace NtStreamer.Telemetry.Cpu.Windows;

/// <summary>
/// Читает инфу о CPU через Win32/PnP API (SetupAPI + Kernel32), без WMI и COM
/// совместимо с NativeAOT. Бренд берётся из FriendlyName устройств класса Processor,
/// физические ядра из GetLogicalProcessorInformation, потоки из числа устройств.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class Win32CpuInfoProvider : ICpuInfoProvider
{
    private static readonly Regex ClockRegex = new(
        @"@\s*([0-9]+(?:[.,][0-9]+)?)\s*(GHz|MHz)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public CpuInfo? TryRead()
    {
        try
        {
            var name = ReadProcessorName();
            var threads = ReadLogicalThreadCount();
            var cores = ReadPhysicalCoreCount();

            if (name is null && cores == 0 && threads == 0)
            {
                return null;
            }

            if (cores <= 0)
            {
                cores = threads;
            }

            return new CpuInfo
            {
                Name = name, PhysicalCores = cores, LogicalThreads = threads, MaxClockMhz = ParseClock(name)
            };
        }
        catch
        {
            // Инфа о CPU не критична - просто не отдаём её
            return null;
        }
    }

    /// <summary>Бренд CPU из FriendlyName устройств класса Processor (по одному на логический процессор)</summary>
    private static string? ReadProcessorName()
    {
        string? name = null;

        using SetupAPI.SafeHDEVINFO devices = SetupAPI.SetupDiGetClassDevs(
            SetupAPI.GUID_DEVCLASS_PROCESSOR, null, default, SetupAPI.DIGCF.DIGCF_PRESENT);
        if (devices.IsInvalid)
        {
            return null;
        }

        for (uint index = 0;; index++)
        {
            var data = new SetupAPI.SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SetupAPI.SP_DEVINFO_DATA>() };

            if (!SetupAPI.SetupDiEnumDeviceInfo(devices, index, ref data))
            {
                break;
            }

            var value = GetString(devices, data, SetupAPI.DEVPKEY_Device_FriendlyName)
                        ?? GetString(devices, data, SetupAPI.DEVPKEY_Device_DeviceDesc);

            if (!string.IsNullOrWhiteSpace(value))
            {
                name = value.Trim();
                break;
            }
        }

        return name;
    }

    /// <summary>Логические потоки: число устройств класса Processor, иначе Environment.ProcessorCount</summary>
    private static int ReadLogicalThreadCount()
    {
        var count = 0;

        using SetupAPI.SafeHDEVINFO devices = SetupAPI.SetupDiGetClassDevs(
            SetupAPI.GUID_DEVCLASS_PROCESSOR, null, default, SetupAPI.DIGCF.DIGCF_PRESENT);
        if (devices.IsInvalid)
        {
            return Environment.ProcessorCount;
        }

        for (uint index = 0;; index++)
        {
            var data = new SetupAPI.SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SetupAPI.SP_DEVINFO_DATA>() };

            if (!SetupAPI.SetupDiEnumDeviceInfo(devices, index, ref data))
            {
                break;
            }

            count++;
        }

        return count > 0 ? count : Environment.ProcessorCount;
    }

    /// <summary>
    /// Физические ядра: GetLogicalProcessorInformation(RelationProcessorCore) - по одной записи на ядро.
    /// </summary>
    private static int ReadPhysicalCoreCount()
    {
        if (!Kernel32.GetLogicalProcessorInformation(out Kernel32.SYSTEM_LOGICAL_PROCESSOR_INFORMATION[] info)
                .Succeeded)
        {
            return 0;
        }

        var cores = 0;
        foreach (Kernel32.SYSTEM_LOGICAL_PROCESSOR_INFORMATION entry in info)
        {
            if (entry.Relationship == Kernel32.LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore)
            {
                cores++;
            }
        }

        return cores;
    }

    /// <summary>Базовая частота вида "@ 3.10GHz" из бренда; null, если в имени её нет</summary>
    private static double? ParseClock(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        Match match = ClockRegex.Match(name);
        if (!match.Success)
        {
            return null;
        }

        var number = match.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return match.Groups[2].Value.Equals("GHz", StringComparison.OrdinalIgnoreCase)
            ? value * 1000.0
            : value;
    }

    private static string? GetString(SetupAPI.SafeHDEVINFO devices, in SetupAPI.SP_DEVINFO_DATA data,
        SetupAPI.DEVPROPKEY key)
    {
        return SetupAPI.SetupDiGetDeviceProperty(devices, data, key, out var value) && value is string s
            ? s
            : null;
    }
}
