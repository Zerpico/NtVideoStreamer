using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>Общий объём RAM (MemTotal из /proc/meminfo); используется как shared-память iGPU.</summary>
internal static class LinuxSystemInfo
{
    public static ulong TotalMemoryBytes()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (!line.StartsWith("MemTotal:", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 &&
                    ulong.TryParse(parts[1], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var kibibytes))
                {
                    return kibibytes * 1024UL;
                }
            }
        }
        catch
        {
            // нет доступа, считаем неизвестным
        }

        return 0;
    }
}
