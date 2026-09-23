using System.Globalization;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>Динамическое состояние AMD-карты из sysfs.</summary>
internal sealed record AmdGpuState(
    ulong? VramTotal,
    ulong? VramUsed,
    ulong? GttTotal,
    ulong? GttUsed,
    double? BusyPercent);

/// <summary>
/// AMD через sysfs amdgpu: память VRAM/GTT и общая загрузка gpu_busy_percent.
/// Файлов может не быть (старое ядро/radeon), тогда соответствующие поля null.
/// </summary>
internal sealed class AmdSysfsBackend
{
    public bool IsSupported(string driver) =>
        driver.Equals("amdgpu", StringComparison.OrdinalIgnoreCase) ||
        driver.Equals("radeon", StringComparison.OrdinalIgnoreCase);

    public AmdGpuState Read(LinuxDrmDevice device)
    {
        var dir = $"/sys/class/drm/{device.CardName}/device";

        return new AmdGpuState(
            ReadUlong(Path.Combine(dir, "mem_info_vram_total")),
            ReadUlong(Path.Combine(dir, "mem_info_vram_used")),
            ReadUlong(Path.Combine(dir, "mem_info_gtt_total")),
            ReadUlong(Path.Combine(dir, "mem_info_gtt_used")),
            ReadDouble(Path.Combine(dir, "gpu_busy_percent")));
    }

    private static ulong? ReadUlong(string path)
    {
        try
        {
            var text = File.ReadAllText(path).Trim();
            return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static double? ReadDouble(string path)
    {
        try
        {
            var text = File.ReadAllText(path).Trim();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }
        catch
        {
            return null;
        }
    }
}
