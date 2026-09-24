using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>
/// Локальная память Intel (Arc и прочие дискретные): lmem_total_bytes в каталоге карты
/// или physical_vram_size_bytes у tile-устройств. У встроенной графики вернёт 0.
/// </summary>
internal static class IntelLocalMemory
{
    public static ulong Read(string cardName)
    {
        if (cardName.Length == 0)
        {
            return 0;
        }

        var cardPath = $"/sys/class/drm/{cardName}";
        if (TryReadUlong($"{cardPath}/lmem_total_bytes", out var lmem) && lmem > 0)
        {
            return lmem;
        }

        var devicePath = $"{cardPath}/device";
        if (!Directory.Exists(devicePath))
        {
            return 0;
        }

        try
        {
            foreach (var tile in Directory.GetDirectories(devicePath))
            {
                if (!Path.GetFileName(tile).StartsWith("tile", StringComparison.Ordinal))
                {
                    continue;
                }

                if (TryReadUlong($"{tile}/physical_vram_size_bytes", out var vram) && vram > 0)
                {
                    return vram;
                }
            }
        }
        catch
        {
            // нет доступа
        }

        return 0;
    }

    private static bool TryReadUlong(string path, out ulong value)
    {
        value = 0;
        try
        {
            var text = File.ReadAllText(path).Trim();
            return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
        catch
        {
            return false;
        }
    }
}
