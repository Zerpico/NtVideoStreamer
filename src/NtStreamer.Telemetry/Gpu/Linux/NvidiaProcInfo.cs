using System.Globalization;
using System.Text.RegularExpressions;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>
/// Источники NVIDIA без NVML (проприетарный драйвер): /proc/driver/nvidia.
/// Nouveau сюда не пишет: там этих данных нет, но это и не ошибка
/// </summary>
internal static partial class NvidiaProcInfo
{
    private const string ProcRoot = "/proc/driver/nvidia";
    private const string GpusRoot = ProcRoot + "/gpus";

    [GeneratedRegex(@"\b\d+\.\d+(\.\d+)?\b")]
    private static partial Regex VersionPattern();

    public static string? Model(string busId) => ReadGpuValue(busId, "Model");

    public static bool IsExcluded(string busId) =>
        string.Equals(ReadGpuValue(busId, "GPU Excluded"), "Yes", StringComparison.OrdinalIgnoreCase);

    public static string? DriverVersion()
    {
        var text = ReadFirstLine(ProcRoot + "/version");
        if (text.Length == 0)
        {
            return null;
        }

        var match = VersionPattern().Match(text);
        return match.Success ? match.Value : null;
    }

    private static string? ReadGpuValue(string busId, string key)
    {
        if (busId.Length == 0)
        {
            return null;
        }

        try
        {
            var path = Path.Combine(GpusRoot, busId, "information");
            if (!File.Exists(path))
            {
                return null;
            }

            foreach (var line in File.ReadLines(path))
            {
                var separator = line.IndexOf(':');
                if (separator < 0)
                {
                    continue;
                }

                if (line.AsSpan(0, separator).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    var value = line[(separator + 1)..].Trim();
                    return value.Length != 0 ? value : null;
                }
            }
        }
        catch
        {
            // нет доступа, считаем неизвестным
        }

        return null;
    }

    private static string ReadFirstLine(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadLines(path).FirstOrDefault()?.Trim() ?? string.Empty : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}