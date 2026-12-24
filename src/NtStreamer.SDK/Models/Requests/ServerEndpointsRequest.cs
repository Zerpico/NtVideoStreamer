namespace NtStreamer.SDK.Models.Requests;

public sealed class ServerProtocolRequest
{
    /// <summary> Транспорт </summary>
    public required StreamTransport Name { get; set; }

    /// <summary> Порт </summary>
    public required ushort Port { get; set; }
}

public class ServerEndpointsRequest
{
    public required IReadOnlyList<ServerProtocolRequest> Protocols { get; set; }
}
