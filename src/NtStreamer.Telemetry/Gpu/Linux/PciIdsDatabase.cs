using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>
/// Человекочитаемые имена устройств из базы pci.ids (если она есть в системе).
/// Никаких CLI, только чтение файла.
/// </summary>
internal static class PciIdsDatabase
{
    private static readonly string[] CandidatePaths =
    {
        "/usr/share/misc/pci.ids",
        "/usr/share/hwdata/pci.ids",
        "/usr/share/pci.ids",
        "/var/lib/pciutils/pci.ids",
    };

    private static Dictionary<(uint Vendor, uint Device), string>? _map;

    public static string? Lookup(uint vendorId, uint deviceId)
    {
        var map = Load();
        if (!map.TryGetValue((vendorId, deviceId), out var raw) || raw.Length == 0)
        {
            return null;
        }

        return ExtractMarketingName(raw);
    }

    /// <summary>
    /// В pci.ids имя обычно вида "Codename [Marketing Name]". Берём маркетинговую
    /// часть из скобок, если она есть, иначе всё имя целиком.
    /// </summary>
    private static string ExtractMarketingName(string raw)
    {
        var open = raw.IndexOf('[');
        var close = raw.IndexOf(']');
        if (open >= 0 && close > open + 1)
        {
            var inner = raw[(open + 1)..close].Trim();
            if (inner.Length > 0)
            {
                return inner;
            }
        }

        return raw;
    }

    private static Dictionary<(uint, uint), string> Load()
    {
        if (_map is not null)
        {
            return _map;
        }

        _map = new Dictionary<(uint, uint), string>();

        foreach (var path in CandidatePaths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                Parse(path, _map);
                break;
            }
            catch
            {
                _map.Clear();
            }
        }

        return _map;
    }

    private static void Parse(string path, Dictionary<(uint, uint), string> map)
    {
        uint currentVendor = 0;

        foreach (var raw in File.ReadLines(path))
        {
            if (raw.Length == 0 || raw[0] == '#')
            {
                continue;
            }

            if (raw[0] == '\t')
            {
                // Два таба это подсистема, пропускаем. Один таб это устройство.
                if (raw.Length > 1 && raw[1] == '\t')
                {
                    continue;
                }

                var text = raw[1..].Trim();
                if (TrySplitId(text, out var deviceId, out var name) && currentVendor != 0 && name.Length > 0)
                {
                    map[(currentVendor, deviceId)] = name;
                }
            }
            else if (TrySplitId(raw.Trim(), out var vendorId, out _))
            {
                currentVendor = vendorId;
            }
        }
    }

    private static bool TrySplitId(string text, out uint id, out string name)
    {
        // Формат: "9bc5  CometLake-H GT2 [UHD Graphics]"
        var separator = text.IndexOf("  ", StringComparison.Ordinal);
        var idPart = separator > 0 ? text[..separator] : text;
        name = separator > 0 ? text[(separator + 2)..].Trim() : string.Empty;

        return uint.TryParse(idPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
    }
}
