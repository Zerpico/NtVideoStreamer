using System.Globalization;

namespace NtStreamer.Telemetry.Cpu.Linux;

/// <summary>
/// Читает инфу о CPU из /proc/cpuinfo (best-effort). Частоту сначала пробует из cpufreq,
/// иначе берёт "cpu MHz" из /proc/cpuinfo - это текущая, не максимальная, но сойдёт.
/// </summary>
internal sealed class ProcCpuInfoProvider : ICpuInfoProvider
{
    public CpuInfo? TryRead()
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines("/proc/cpuinfo");
        }
        catch
        {
            return null;
        }

        string? name = null;
        double? cpuMhz = null;
        var processors = 0;
        var coresPerSocket = 0;
        string? physicalId = null;
        string? coreId = null;

        var physicalIds = new HashSet<string>(StringComparer.Ordinal);
        var corePairs = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in lines)
        {
            var sep = line.IndexOf(':');
            if (sep < 0)
                continue;

            var key = line[..sep].Trim();
            var value = line[(sep + 1)..].Trim();

            switch (key)
            {
                case "processor":
                    // Блок про очередное логическое ядро. Фиксируем пару предыдущего блока.
                    processors++;
                    AddCorePair(corePairs, physicalId, coreId);
                    physicalId = null;
                    coreId = null;
                    break;
                case "model name":
                    name ??= value;
                    break;
                case "cpu MHz":
                    if (cpuMhz is null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz))
                        cpuMhz = mhz;
                    break;
                case "cpu cores":
                    if (coresPerSocket == 0 && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cps))
                        coresPerSocket = cps;
                    break;
                case "physical id":
                    physicalId = value;
                    physicalIds.Add(value);
                    break;
                case "core id":
                    coreId = value;
                    break;
            }
        }

        AddCorePair(corePairs, physicalId, coreId);

        name ??= ReadDeviceTreeModel();

        // Физические ядра: сначала уникальные (physical id, core id), иначе cpu cores * сокеты.
        var physicalCores = corePairs.Count > 0
            ? corePairs.Count
            : coresPerSocket > 0
                ? coresPerSocket * Math.Max(1, physicalIds.Count)
                : 0;

        if (name is null && processors == 0)
            return null;

        return new CpuInfo
        {
            Name = name,
            PhysicalCores = physicalCores,
            LogicalThreads = processors,
            MaxClockMhz = ReadMaxFreqMhz() ?? cpuMhz
        };
    }

    private static void AddCorePair(HashSet<string> pairs, string? physicalId, string? coreId)
    {
        if (physicalId is not null && coreId is not null)
            pairs.Add(physicalId + "/" + coreId);
    }

    // На ARM /proc/cpuinfo обычно без "model name" - пробуем имя платы из devicetree.
    private static string? ReadDeviceTreeModel()
    {
        try
        {
            var text = File.ReadAllText("/sys/firmware/devicetree/base/model").Trim('\0', ' ', '\n', '\r');
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static double? ReadMaxFreqMhz()
    {
        try
        {
            var text = File.ReadAllText("/sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_max_freq").Trim();
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var khz) && khz > 0)
                return khz / 1000.0;
        }
        catch
        {
            // cpufreq может отсутствовать (в контейнерах, на некоторых ARM)
        }

        return null;
    }
}
