namespace NtStreamer.Frontend.Shared.Services;

/// <summary>
/// Базовый адрес сервера NtStreamer - один на REST-клиент и WebSocket плеера, чтобы не разъезжались.
/// В WASM это origin страницы (<c>HostEnvironment.BaseAddress</c>): фронт опубликован внутрь сервера,
/// запросы одноисточниковые и CORS не участвует. В MAUI своего origin нет, адрес задаётся явно.
/// </summary>
public sealed class ApiEndpoint
{
    public ApiEndpoint(string baseAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseAddress);
        BaseAddress = baseAddress.TrimEnd('/');
    }

    /// <summary> Абсолютный адрес без завершающего слэша, например http://192.168.4.1:8080 </summary>
    public string BaseAddress { get; }

    /// <summary>
    /// Тот же хост и порт, но со схемой ws/wss - WebSocket не умеет относительные адреса,
    /// а браузер требует ws:// для http-страницы и wss:// для https.
    /// </summary>
    public string BuildWebSocketUrl(string relativePath)
    {
        var uri = new Uri(BaseAddress, UriKind.Absolute);
        var scheme = uri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        return $"{scheme}://{uri.Authority}/{relativePath.TrimStart('/')}";
    }
}
