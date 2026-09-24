using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>Результат одного разбора fdinfo: нагрузка по движкам и память (по адаптеру).</summary>
internal sealed record FdinfoSample(
    IReadOnlyDictionary<string, Dictionary<GpuEngine, double>> Engines,
    IReadOnlyDictionary<string, (ulong Dedicated, ulong Shared)> Memory);

/// <summary>
/// Универсальный источник нагрузки по движкам и памяти: /proc/&lt;pid&gt;/fdinfo/&lt;fd&gt;.
/// Работает для любого DRM-драйвера (i915, xe, amdgpu, ...). Занятость считается
/// по дельте накопленного времени движка между замерами, память суммой по процессам.
/// </summary>
/// <remarks>
/// Чужое /proc читается только с правами (root/CAP_SYS_PTRACE). Если доступа нет,
/// собирается то, что видно: это штатная деградация, а не ошибка.
/// Обход всех процессов машины — самая дорогая часть сбора, поэтому вызовы частые
/// не приветствуются и токен проверяется на каждой границе цикла.
/// </remarks>
internal sealed class FdinfoAggregator
{
    private readonly Dictionary<(int Pid, string Client, string Engine), long> _previous = new();
    private readonly Dictionary<(int Pid, string Client), string> _bdfOf = new();
    private DateTime _previousTimestamp;

    /// <summary>Первый вызов отдаёт пустую нагрузку (нет базы для дельт).</summary>
    public FdinfoSample Collect(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var elapsedSeconds = _previousTimestamp == default ? 0 : (now - _previousTimestamp).TotalSeconds;
        var elapsedNs = elapsedSeconds * 1_000_000_000d;

        // _bdfOf перестраиваем заново: иначе ключи завершившихся процессов копятся вечно.
        _bdfOf.Clear();

        var current = new Dictionary<(int, string, string), long>();
        var memory = new Dictionary<(string Bdf, int Pid, string Region), MemoryBytes>();

        foreach (var file in EnumerateFdinfoFiles(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                ParseFile(file, current, memory);
            }
            catch
            {
                // Процесс исчез, нет прав или файл закрылся: пропускаем.
            }
        }

        var engines = BuildEngines(current, elapsedNs);
        var memoryResult = BuildMemory(memory);

        _previous.Clear();
        foreach (var pair in current)
        {
            _previous[pair.Key] = pair.Value;
        }

        _previousTimestamp = now;
        return new FdinfoSample(engines, memoryResult);
    }

    private Dictionary<string, Dictionary<GpuEngine, double>> BuildEngines(
        Dictionary<(int Pid, string Client, string Engine), long> current,
        double elapsedNs)
    {
        var result = new Dictionary<string, Dictionary<GpuEngine, double>>();
        if (elapsedNs <= 0)
        {
            return result;
        }

        var accumulated = new Dictionary<(string Bdf, GpuEngine Engine), double>();

        foreach (var (key, value) in current)
        {
            if (!_previous.TryGetValue(key, out var previous) ||
                !_bdfOf.TryGetValue((key.Item1, key.Item2), out var bdf))
            {
                continue;
            }

            var delta = value - previous;
            if (delta < 0 || delta > elapsedNs)
            {
                continue;
            }

            foreach (var engine in MapEngines(key.Item3))
            {
                var engineKey = (bdf, engine);
                accumulated[engineKey] = accumulated.GetValueOrDefault(engineKey) + delta;
            }
        }

        foreach (var ((bdf, engine), nanoseconds) in accumulated)
        {
            if (!result.TryGetValue(bdf, out var engines))
            {
                engines = new Dictionary<GpuEngine, double>();
                result[bdf] = engines;
            }

            engines[engine] = Math.Clamp(nanoseconds / elapsedNs, 0.0, 1.0);
        }

        return result;
    }

    private static Dictionary<string, (ulong Dedicated, ulong Shared)> BuildMemory(
        Dictionary<(string Bdf, int Pid, string Region), MemoryBytes> memory)
    {
        var dedicated = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        var shared = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);

        foreach (var ((bdf, _, region), bytes) in memory)
        {
            var value = bytes.Preferred > 0 ? bytes.Preferred : bytes.Fallback;
            if (value == 0)
            {
                continue;
            }

            switch (ClassifyRegion(region))
            {
                case MemoryKind.Dedicated:
                    dedicated[bdf] = dedicated.GetValueOrDefault(bdf) + value;
                    break;
                case MemoryKind.Shared:
                    shared[bdf] = shared.GetValueOrDefault(bdf) + value;
                    break;
            }
        }

        var result = new Dictionary<string, (ulong, ulong)>(StringComparer.OrdinalIgnoreCase);
        foreach (var bdf in dedicated.Keys.Union(shared.Keys, StringComparer.OrdinalIgnoreCase))
        {
            result[bdf] = (dedicated.GetValueOrDefault(bdf), shared.GetValueOrDefault(bdf));
        }

        return result;
    }

    private static IEnumerable<string> EnumerateFdinfoFiles(CancellationToken cancellationToken)
    {
        if (!Directory.Exists("/proc"))
        {
            yield break;
        }

        foreach (var processDir in Directory.EnumerateDirectories("/proc"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!int.TryParse(Path.GetFileName(processDir), out _))
            {
                continue;
            }

            var fdinfoDir = Path.Combine(processDir, "fdinfo");
            string[] files;
            try
            {
                files = Directory.GetFiles(fdinfoDir);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }
        }
    }

    private void ParseFile(
        string path,
        Dictionary<(int, string, string), long> current,
        Dictionary<(string Bdf, int Pid, string Region), MemoryBytes> memory)
    {
        var fdinfoDir = Path.GetDirectoryName(path)!;       // /proc/<pid>/fdinfo
        var processDir = Path.GetDirectoryName(fdinfoDir)!; // /proc/<pid>
        if (!int.TryParse(Path.GetFileName(processDir), out var pid))
        {
            return;
        }

        string? bdf = null;
        string? client = null;
        var engines = new List<(string Name, long Nanoseconds)>();
        var memoryLines = new List<(string Region, ulong Bytes, bool Preferred)>();

        foreach (var line in File.ReadLines(path))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();

            if (key == "drm-pdev" || key == "pdev")
            {
                bdf = value;
            }
            else if (key == "drm-client-id")
            {
                client = value;
            }
            else if (key.StartsWith("drm-engine-", StringComparison.Ordinal))
            {
                engines.Add((key["drm-engine-".Length..], ParseLong(value)));
            }
            else if (TryParseMemoryKey(key, out var region, out var preferred))
            {
                memoryLines.Add((region, ParseKibibytes(value), preferred));
            }
        }

        if (bdf is null || client is null)
        {
            return;
        }

        _bdfOf[(pid, client)] = bdf;
        foreach (var (name, nanoseconds) in engines)
        {
            current[(pid, client, name)] = nanoseconds;
        }

        foreach (var (region, bytes, preferred) in memoryLines)
        {
            var key = (bdf, pid, region);
            var existing = memory.GetValueOrDefault(key);
            if (preferred)
            {
                existing.Preferred += bytes;
            }
            else
            {
                existing.Fallback += bytes;
            }

            memory[key] = existing;
        }
    }

    /// <summary>Распознать ключ памяти fdinfo: "drm-memory-x", "drm-total-x" или старые "vram mem"/"gtt mem".</summary>
    private static bool TryParseMemoryKey(string key, out string region, out bool preferred)
    {
        if (key.StartsWith("drm-memory-", StringComparison.Ordinal))
        {
            region = NormalizeRegion(key["drm-memory-".Length..]);
            preferred = true;
            return region.Length > 0;
        }

        if (key.StartsWith("drm-total-", StringComparison.Ordinal))
        {
            region = NormalizeRegion(key["drm-total-".Length..]);
            preferred = false;
            return region.Length > 0;
        }

        if (key is "vram mem" or "gtt mem")
        {
            region = NormalizeRegion(key);
            preferred = false;
            return true;
        }

        region = string.Empty;
        preferred = false;
        return false;
    }

    private static string NormalizeRegion(string region)
    {
        // "system0" -> "system", "vram mem" -> "vram mem"
        var normalized = new string(region.Where(c => !char.IsAsciiDigit(c)).ToArray()).Trim();
        return normalized.ToLowerInvariant();
    }

    private static MemoryKind ClassifyRegion(string region)
    {
        if (region.Contains("vram") || region.Contains("local"))
        {
            return MemoryKind.Dedicated;
        }

        if (region.Contains("gtt") || region.Contains("system"))
        {
            return MemoryKind.Shared;
        }

        return MemoryKind.Other;
    }

    private static long ParseLong(string value)
    {
        var space = value.IndexOf(' ');
        var number = space > 0 ? value[..space] : value;
        return long.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;
    }

    private static ulong ParseKibibytes(string value)
    {
        var space = value.IndexOf(' ');
        var number = space > 0 ? value[..space] : value;
        return ulong.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kibibytes)
            ? kibibytes * 1024UL
            : 0;
    }

    /// <summary>Нормализация имён движков DRM к логическим.</summary>
    private static IEnumerable<GpuEngine> MapEngines(string engineName)
    {
        switch (engineName.ToLowerInvariant())
        {
            case "render":
            case "gfx":
            case "gr":
                yield return GpuEngine.General;
                break;

            // Intel i915: video = encode + decode вместе.
            case "video":
                yield return GpuEngine.Decode;
                yield return GpuEngine.Encode;
                break;

            case "video-enhance":
                yield return GpuEngine.VideoProcessing;
                break;

            case "compute":
                yield return GpuEngine.Compute;
                break;

            case "copy":
                yield return GpuEngine.Copy;
                break;

            case "enc":
                yield return GpuEngine.Encode;
                break;

            case "dec":
                yield return GpuEngine.Decode;
                break;
        }
    }

    private struct MemoryBytes
    {
        public ulong Preferred;
        public ulong Fallback;
    }

    private enum MemoryKind
    {
        Other,
        Dedicated,
        Shared,
    }
}
