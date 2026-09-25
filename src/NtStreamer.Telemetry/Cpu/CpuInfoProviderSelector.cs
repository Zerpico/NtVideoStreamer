using NtStreamer.Telemetry.Cpu.Linux;
using NtStreamer.Telemetry.Cpu.Windows;

namespace NtStreamer.Telemetry.Cpu;

/// <summary>Выбор провайдера инфы о CPU под текущую платформу.</summary>
public static class CpuInfoProviderSelector
{
    /// <summary>Создать провайдер под текущую ОС; null, если платформа не поддерживается.</summary>
    public static ICpuInfoProvider? TryCreate()
    {
        if (OperatingSystem.IsWindows())
        {
            return new Win32CpuInfoProvider();
        }

        if (OperatingSystem.IsLinux())
        {
            return new ProcCpuInfoProvider();
        }

        return null;
    }
}
