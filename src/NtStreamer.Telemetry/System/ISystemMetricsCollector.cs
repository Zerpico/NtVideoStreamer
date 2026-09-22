namespace NtStreamer.Telemetry;

public interface ISystemMetricsCollector
{
    SystemMetricsSnapshot GetCurrentSnapshot();
}
