namespace NtStreamer.Telemetry.Configuration;

public class TelemetryConfig
{
    public bool Enabled { get; set; } = true;
    public int BitrateCalculationIntervalMs { get; set; } = 1000;
    public int BitrateBufferSize { get; set; } = 30;
    public bool EnableOpenTelemetry { get; set; } = true;
}
