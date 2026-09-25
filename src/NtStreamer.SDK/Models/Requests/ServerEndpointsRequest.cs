namespace NtStreamer.SDK.Models.Requests;

public sealed class ServerProtocolRequest
{
    /// <summary> Транспорт </summary>
    public StreamTransport Name { get; set; }

    /// <summary> Порт </summary>
    public ushort Port { get; set; }
}

public class ServerEndpointsRequest
{
    public IReadOnlyList<ServerProtocolRequest> Protocols { get; set; } = [];
}
