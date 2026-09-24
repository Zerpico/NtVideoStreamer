namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Снимок состояния всех GPU на момент времени.
/// </summary>
public sealed record GpuSnapshot(DateTimeOffset Timestamp, IReadOnlyList<GpuInfo> Gpus);
