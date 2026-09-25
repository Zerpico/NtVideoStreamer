using System.Management;
using System.Runtime.Versioning;

namespace NtStreamer.Telemetry.Cpu.Windows;

/// <summary>
/// Читает инфу о CPU из WMI (Win32_Processor). На multi-socket суммирует ядра и потоки,
/// частоту берёт максимальную.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WmiCpuInfoProvider : ICpuInfoProvider
{
    public CpuInfo? TryRead()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            using var results = searcher.Get();

            string? name = null;
            var cores = 0;
            var threads = 0;
            double? maxClock = null;

            foreach (var item in results)
            {
                name ??= item["Name"]?.ToString()?.Trim();

                if (TryToInt(item["NumberOfCores"], out var c))
                    cores += c;
                if (TryToInt(item["NumberOfLogicalProcessors"], out var l))
                    threads += l;
                if (TryToInt(item["MaxClockSpeed"], out var mhz))
                    maxClock = Math.Max(maxClock ?? 0, mhz);
            }

            if (name is null && cores == 0 && threads == 0)
                return null;

            return new CpuInfo
            {
                Name = name,
                PhysicalCores = cores,
                LogicalThreads = threads,
                MaxClockMhz = maxClock
            };
        }
        catch
        {
            // WMI недоступен - не критично, инфы просто не будет
            return null;
        }
    }

    private static bool TryToInt(object? value, out int result)
    {
        result = 0;
        if (value is null)
            return false;

        try
        {
            result = Convert.ToInt32(value);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
