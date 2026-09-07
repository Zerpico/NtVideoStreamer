namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Сетевые точки входа сервера: на каком хосте и по каким протоколам/портам он доступен.
/// Клиент склеивает абсолютный адрес потока сам: <c>{scheme}://{host}:{port}{path}</c>,
/// где <c>path</c> берётся из <c>GET /api/v1/channels/{path}/playback</c>.
/// </summary>
public sealed class ServerEndpointsResponse
{
    /// <summary>Хост, по которому сервер доступен извне (физический IPv4 машины).</summary>
    public string Host { get; set; } = "";

    public IReadOnlyList<ServerProtocolResponse> Protocols { get; set; } =
        System.Array.Empty<ServerProtocolResponse>();
}

/// <summary>Протокол сервера и его порт.</summary>
public sealed class ServerProtocolResponse
{
    /// <summary>
    /// Имя протокола, совпадает с <c>transport</c> способов воспроизведения:
    /// <c>http</c>, <c>ws</c>, <c>rtsp</c>.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>Схема URL: <c>http</c> | <c>ws</c> | <c>rtsp</c>.</summary>
    public string Scheme { get; set; } = "";

    public int Port { get; set; }
}
