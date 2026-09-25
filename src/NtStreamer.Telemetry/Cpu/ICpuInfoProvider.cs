namespace NtStreamer.Telemetry.Cpu;

/// <summary>Источник статичной инфы о CPU под конкретную платформу.</summary>
public interface ICpuInfoProvider
{
    /// <summary>Прочитать инфу; null - источник недоступен.</summary>
    CpuInfo? TryRead();
}
