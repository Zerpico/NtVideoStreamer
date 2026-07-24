namespace NtStreamer.Telemetry.Configuration;

public class TelemetryConfig
{
    public bool Enabled { get; set; } = true;
    public int BitrateCalculationIntervalMs { get; set; } = 1000;
    public double BitrateWindowSeconds { get; set; } = 10;
    public int BitrateMinSamples { get; set; } = 30;
    public double BitrateEwmaAlpha { get; set; } = 0.15;
    public bool EnableOpenTelemetry { get; set; } = true;
}
