namespace NtStreamer.Telemetry.Configuration;

public class TelemetryConfig
{
    public bool Enabled { get; set; } = true;
    public double BitrateWindowSeconds { get; set; } = 10;
    public double BitrateEwmaAlpha { get; set; } = 0.3;
    public bool EnableOpenTelemetry { get; set; } = true;

    /// <summary>
    /// Окно усреднения латентности стадий, с. avg/min/max считаются только по замерам
    /// за последние N секунд, а не размазываются по всей истории
    /// </summary>
    public double LatencyWindowSeconds { get; set; } = 5;

    /// <summary> Ёмкость очереди событий. При переполнении события отбрасываются, publish не блокируется </summary>
    public int EventQueueCapacity { get; set; } = 65536;

    /// <summary> Период пересборки снапшота метрик агрегатором, мс </summary>
    public int SnapshotIntervalMs { get; set; } = 1000;

    /// <summary> Время жизни ячейки метрик без событий, с (подстраховка от потери ChannelClosed). 0 - отключить TTL.
    public int CellTtlSeconds { get; set; } = 30;

    /// <summary>
    /// Время жизни отдельной стадии без событий,
    /// смена набора стадий - штатное событие рантайма (напр. отключили транскодирование), молчащие decode/encode должны
    /// быстро исчезать из снимка по ttl. 0 - отключить выселение
    /// </summary>
    public int StageTtlSeconds { get; set; } = 5;
}
