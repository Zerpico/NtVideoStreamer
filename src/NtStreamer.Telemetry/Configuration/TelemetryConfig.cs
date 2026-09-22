namespace NtStreamer.Telemetry.Configuration;

public class TelemetryConfig
{
    public bool Enabled { get; set; } = true;
    public double BitrateWindowSeconds { get; set; } = 10;
    public double BitrateEwmaAlpha { get; set; } = 0.3;
    public bool EnableOpenTelemetry { get; set; } = true;

    /// <summary>
    /// Окно скользящего усреднения латентности стадий (чтение/декод/энкод/раздача), с.
    /// avg/min/max считаются только по замерам за последние N секунд — метрика реагирует на
    /// недавнее состояние, а не размазывается по всей истории.
    /// </summary>
    public double LatencyWindowSeconds { get; set; } = 5;

    // ── Push-конвейер метрик ──────────────────────────────────────

    /// <summary>Ёмкость очереди событий телеметрии. При переполнении события отбрасываются (с учётом числа дропов), publish не блокируется.</summary>
    public int EventQueueCapacity { get; set; } = 65536;

    /// <summary>Период пересборки снапшота метрик агрегатором, мс.</summary>
    public int SnapshotIntervalMs { get; set; } = 1000;

    /// <summary>Время жизни ячейки метрик без событий (подстраховка на случай потери ChannelClosed), с. 0 — отключить TTL.</summary>
    public int CellTtlSeconds { get; set; } = 30;

    /// <summary>
    /// Время жизни отдельной стадии (трек, стадия) без событий, с. Короче <see cref="CellTtlSeconds"/>,
    /// т.к. смена набора стадий — штатное событие рантайма (напр. выключение транскодирования):
    /// молчащие decode/encode должны быстро исчезать из снимка, а не висеть замороженными.
    /// 0 — отключить выселение стадий.
    /// </summary>
    public int StageTtlSeconds { get; set; } = 5;
}
