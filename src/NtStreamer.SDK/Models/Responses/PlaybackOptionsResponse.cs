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

    /// <summary>
    /// Треки канала, которые этот способ может отдать (с индексами и кодеками). Клиент сам
    /// выбирает поднабор и передаёт его параметром <c>?tracks=</c> при подключении.
    /// </summary>
    public IReadOnlyList<PlaybackTrackResponse> Tracks { get; set; } = System.Array.Empty<PlaybackTrackResponse>();
}

/// <summary>Один трек, доступный через конкретный способ доставки.</summary>
public sealed class PlaybackTrackResponse
{
    public int Index { get; set; }

    /// <summary>Тип медиа: <c>video</c> | <c>audio</c> | <c>subtitle</c>.</summary>
    public string MediaType { get; set; } = "";

    /// <summary>Кодек трека, например <c>H264</c> или <c>MP3</c>.</summary>
    public string CodecType { get; set; } = "";
}
