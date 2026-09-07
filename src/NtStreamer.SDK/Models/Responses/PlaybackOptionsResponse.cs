namespace NtStreamer.SDK.Models.Responses;

/// <summary>
/// Способы воспроизведения канала, которые поддерживает сервер. Клиент выбирает из них
/// подходящий по своим возможностям (браузер/плеер) и подключается по указанному URL.
/// </summary>
public sealed class PlaybackOptionsResponse
{
    public IReadOnlyList<PlaybackOptionResponse> Options { get; set; } = System.Array.Empty<PlaybackOptionResponse>();
}

/// <summary>Один способ воспроизведения (транспорт + контейнер + адрес подключения).</summary>
public sealed class PlaybackOptionResponse
{
    /// <summary>Идентификатор способа: <c>mse-fmp4</c>, <c>mse-webm</c>, <c>rtsp</c>, ...</summary>
    public string Id { get; set; } = "";

    /// <summary>Транспорт: <c>ws</c> | <c>rtsp</c> | <c>http</c> | <c>webrtc</c>.</summary>
    public string Transport { get; set; } = "";

    /// <summary>Контейнер: <c>fmp4</c> | <c>webm</c>; <c>null</c> — контейнера нет (RTSP).</summary>
    public string? Container { get; set; }

    /// <summary>
    /// Относительный путь эндпоинта, например <c>/mse/webm/ch0</c> или <c>/ch0</c>.
    /// Схему/host/порт клиент подставляет сам из <c>GET /api/v1/server/endpoints</c>
    /// по значению <see cref="Transport"/>.
    /// </summary>
    public string Path { get; set; } = "";

    /// <summary>Кодеки канала, которые этот способ реально доставит.</summary>
    public IReadOnlyList<string> Codecs { get; set; } = System.Array.Empty<string>();
}
