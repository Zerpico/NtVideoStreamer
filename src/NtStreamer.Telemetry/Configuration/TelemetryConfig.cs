namespace NtStreamer.Telemetry.Configuration;

public class TelemetryConfig
{
    public bool Enabled { get; set; } = true;
    public int BitrateCalculationIntervalMs { get; set; } = 1000;
    public double BitrateWindowSeconds { get; set; } = 10;
    public int BitrateMinSamples { get; set; } = 30;
    public double BitrateEwmaAlpha { get; set; } = 0.15;
    public bool EnableOpenTelemetry { get; set; } = true;

    // ── Push-конвейер метрик ──────────────────────────────────────

    /// <summary>Ёмкость очереди событий телеметрии. При переполнении события отбрасываются (с учётом числа дропов), publish не блокируется.</summary>
    public int EventQueueCapacity { get; set; } = 65536;

    /// <summary>Период пересборки снапшота метрик агрегатором, мс.</summary>
    public int SnapshotIntervalMs { get; set; } = 1000;

    /// <summary>Время жизни ячейки метрик без событий (подстраховка на случай потери ChannelClosed), с. 0 — отключить TTL.</summary>
    public int CellTtlSeconds { get; set; } = 30;
}
