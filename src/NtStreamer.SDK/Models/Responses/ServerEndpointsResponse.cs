using NtStreamer.SDK.Models;

namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Сетевые точки входа сервера: host и протоколы/порты. Абсолютный адрес потока клиент
/// склеивает сам: {scheme}://{host}:{port}{path}, где path берётся из playback-эндпоинта канала.
/// </summary>
public sealed class ServerEndpointsResponse
{
    /// <summary> Хост, по которому сервер доступен извне (физический IPv4 машины) </summary>
    public string Host { get; set; } = "";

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
