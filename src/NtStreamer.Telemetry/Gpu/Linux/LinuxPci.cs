using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>Утилиты для PCI-устройств Linux: нормализация BDF, фильтр виртуальных GPU, версия драйвера.</summary>
internal static class LinuxPci
{
    private static readonly HashSet<uint> VirtualVendors =
    [
        0x1af4, // virtio
        0x1b36, // QEMU / QXL
        0x1234, // Bochs
        0x15ad, // VMware
        0x80ee, // VirtualBox
        0x1414, // Microsoft (Basic Render / Hyper-V)
        0x1d0f, // Amazon
        0x1013, // Cirrus
        0x0000,
        0xffff,
    ];

    private static readonly HashSet<string> VirtualDrivers = new(StringComparer.OrdinalIgnoreCase)
    {
        "virtio-pci", "virtio_pci", "virtio-gpu", "virtio_gpu",
        "vmwgfx", "qxl", "bochs-drm", "bochs", "cirrus",
        "vboxvideo", "hyperv_drm", "hyperv_fb", "simpledrm",
        "simple-framebuffer", "vgem", "vkms", "vmware",
    };

    public static bool IsVirtual(uint vendorId, string driver) =>
        VirtualVendors.Contains(vendorId) || (driver.Length != 0 && VirtualDrivers.Contains(driver));

    /// <summary>Привести BDF к виду "dddd:bb:dd.f" (4-значный domain, нижний регистр).</summary>
    public static string NormalizeBusId(string busId)
    {
        var text = busId.Trim().ToLowerInvariant();
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var parts = text.Split(':');
        if (parts.Length < 3)
        {
            return text;
        }

        return uint.TryParse(parts[^3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var domain)
            ? string.Create(CultureInfo.InvariantCulture, $"{domain:x4}:{parts[^2]}:{parts[^1]}")
            : text;
    }

    /// <summary>Версия модуля ядра драйвера, иначе версия ядра.</summary>
    public static string? DescribeDriver(string driver)
    {
        if (driver.Length == 0)
        {
            return null;
        }

        var moduleVersion = ReadFirstLine($"/sys/module/{driver}/version");
        if (moduleVersion.Length != 0)
        {
            return $"{driver} {moduleVersion}";
        }

        var kernel = ReadFirstLine("/proc/sys/kernel/osrelease");
        return kernel.Length != 0 ? $"{driver} ({kernel})" : driver;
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
