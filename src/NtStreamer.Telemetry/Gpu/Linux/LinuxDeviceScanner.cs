using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>Одно видеоустройство Linux.</summary>
internal sealed record LinuxDrmDevice(
    string Bdf,
    string CardName,
    string Driver,
    uint VendorId,
    uint DeviceId)
{
    /// <summary>Есть ли DRM-узел (cardN/renderD*); без него метрик не будет.</summary>
    public bool HasDrmNode => CardName.Length != 0;
}

/// <summary>
/// Обнаружение GPU через /sys/bus/pci/devices по классу 0x03 (display controller).
/// Так находится и карта без DRM-узла/драйвера, что важно для hybrid-систем.
/// Даёт PCI-адрес (BDF), общий ключ для связывания с NVML и fdinfo.
/// </summary>
internal static class LinuxDeviceScanner
{
    private const string PciRoot = "/sys/bus/pci/devices";
    private const uint DisplayControllerClass = 0x03;

    public static IReadOnlyList<LinuxDrmDevice> Scan(CancellationToken cancellationToken = default)
    {
        var result = new List<LinuxDrmDevice>();

        if (!Directory.Exists(PciRoot))
        {
            return result;
        }

        foreach (var pci in Directory.EnumerateDirectories(PciRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryReadHex($"{pci}/class", out var deviceClass) || (deviceClass >> 16) != DisplayControllerClass)
            {
                continue;
            }

            if (!TryReadHex($"{pci}/vendor", out var vendorId))
            {
                continue;
            }

            TryReadHex($"{pci}/device", out var deviceId);

            result.Add(new LinuxDrmDevice(
                LinuxPci.NormalizeBusId(Path.GetFileName(pci)),
                FindDrmNode(pci),
                ResolveDriver(pci),
                vendorId,
                deviceId));
        }

        return result;
    }

    private static string FindDrmNode(string pciPath)
    {
        var drmDir = Path.Combine(pciPath, "drm");
        if (!Directory.Exists(drmDir))
        {
            return string.Empty;
        }

        string? card = null;
        string? render = null;

        try
        {
            foreach (var node in Directory.GetDirectories(drmDir))
            {
                var name = Path.GetFileName(node);
                if (IsCardNode(name))
                {
                    card ??= name;
                }
                else if (IsRenderNode(name))
                {
                    render ??= name;
                }
            }
        }
        catch
        {
            return string.Empty;
        }

        return card ?? render ?? string.Empty;
    }

    private static string ResolveDriver(string pciPath)
    {
        try
        {
            var target = Directory.ResolveLinkTarget(Path.Combine(pciPath, "driver"), returnFinalTarget: true);
            if (target is not null)
            {
                return target.Name;
            }
        }
        catch
        {
            // нет симлинка, читаем uevent
        }

        try
        {
            var uevent = Path.Combine(pciPath, "uevent");
            if (File.Exists(uevent))
            {
                foreach (var line in File.ReadLines(uevent))
                {
                    if (line.StartsWith("DRIVER=", StringComparison.Ordinal))
                    {
                        return line["DRIVER=".Length..].Trim();
                    }
                }
            }
        }
        catch
        {
            // нет доступа
        }

        return string.Empty;
    }

    private static bool IsCardNode(string name)
    {
        if (!name.StartsWith("card", StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = name[4..];
        return suffix.Length > 0 && suffix.All(char.IsAsciiDigit);
    }

    private static bool IsRenderNode(string name)
    {
        if (!name.StartsWith("renderD", StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = name["renderD".Length..];
        return suffix.Length > 0 && suffix.All(char.IsAsciiDigit);
    }

    private static bool TryReadHex(string path, out uint value)
    {
        value = 0;
        try
        {
            var text = File.ReadAllText(path).Trim();
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                text = text[2..];
            }

            return uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }
        catch
        {
            return false;
        }
    }
}
