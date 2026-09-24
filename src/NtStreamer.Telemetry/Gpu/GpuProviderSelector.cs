using NtStreamer.Telemetry.Gpu.Linux;
using NtStreamer.Telemetry.Gpu.Windows;

namespace NtStreamer.Telemetry.Gpu;

/// <summary>Выбор провайдера под текущую платформу.</summary>
public static class GpuProviderSelector
{
    /// <summary>Создать провайдер под текущую ОС; null, если платформа не поддерживается.</summary>
    public static IGpuMetricsProvider? TryCreate()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsGpuProvider();
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxGpuProvider();
        }

        return null;
    }
}
