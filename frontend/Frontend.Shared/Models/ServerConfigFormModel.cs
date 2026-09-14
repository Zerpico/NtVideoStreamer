namespace NtStreamer.Frontend.Shared.Models;

public class ServerConfigFormModel
{
    public ushort HttpPort { get; set; } = 8080;
    public ushort RtspPort { get; set; } = 8554;
}
