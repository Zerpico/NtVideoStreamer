namespace NtStreamer.Frontend.Shared.Services;

/// <summary>
/// Базовый адрес сервера NtStreamer — один на REST-клиент и на WebSocket плеера,
/// чтобы они не разъезжались.
/// <para>
/// В WASM сюда кладут origin страницы (<c>HostEnvironment.BaseAddress</c>): фронт
/// опубликован внутрь самого сервера, поэтому запросы уходят на тот адрес и порт,
/// с которого страницу и открыли — хоть <c>localhost:8080</c>, хоть <c>192.168.4.1:8080</c>.
/// Запросы получаются одноисточниковыми, и CORS в них не участвует вообще.
/// </para>
/// <para>
/// В MAUI своего origin нет (страница живёт по внутреннему адресу WebView),
/// поэтому там адрес сервера задаётся явно.
/// </para>
/// </summary>
public sealed class ApiEndpoint
{
    public ApiEndpoint(string baseAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseAddress);
        BaseAddress = baseAddress.TrimEnd('/');
    }

    /// <summary>Абсолютный адрес без завершающего слэша, например <c>http://192.168.4.1:8080</c>.</summary>
    public string BaseAddress { get; }

    /// <summary>
    /// Тот же хост и порт, но со схемой ws/wss — WebSocket не умеет относительные адреса,
    /// а браузер требует ws:// для http-страницы и wss:// для https.
    /// </summary>
    public string BuildWebSocketUrl(string relativePath)
    {
        var uri = new Uri(BaseAddress, UriKind.Absolute);
        var scheme = uri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        return $"{scheme}://{uri.Authority}/{relativePath.TrimStart('/')}";
    }
}
