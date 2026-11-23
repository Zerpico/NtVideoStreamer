using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Внешний base URL для ссылок «поделиться» и порты протоколов. URL локального воспроизведения
/// клиент строит от адреса выбранного сервера, а не от ExternalBaseUrl.
/// </summary>
public sealed class ServerEndpointsResponse
{
    /// <summary>Публичный URL из ServerConfig или origin текущего HTTP-запроса.</summary>
    public string ExternalBaseUrl { get; set; } = "";

    public IReadOnlyList<ServerProtocolResponse> Protocols { get; set; } = [];
}

/// <summary>Протокол сервера и его порт.</summary>
public sealed class ServerProtocolResponse
{
    /// <summary> Транспорт, совпадающий с Transport способа воспроизведения </summary>
    public StreamTransport Name { get; set; }

    /// <summary> Схема URL: http | ws | rtsp </summary>
    public string Scheme { get; set; } = "";

    public int Port { get; set; }
}
