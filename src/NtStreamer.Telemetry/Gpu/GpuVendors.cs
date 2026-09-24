namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Сопоставление PCI vendor id человекочитаемому имени вендора.
/// </summary>
internal static class GpuVendors
{
    public static string Name(uint vendorId) => vendorId switch
    {
        0x10DE => "NVIDIA",
        0x1002 or 0x1022 => "AMD",
        0x8086 => "Intel",
        0x1414 => "Microsoft",
        _ => $"Unknown (0x{vendorId:X4})",
    };
}
