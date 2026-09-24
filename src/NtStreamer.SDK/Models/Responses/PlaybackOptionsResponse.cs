using NtStreamer.SDK.Models;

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
    /// <summary>Идентификатор способа: mse-fmp4, mse-webm, rtsp, etc.</summary>
    public string Id { get; set; } = "";

    /// <summary>Транспорт доставки</summary>
    public StreamTransport Transport { get; set; }

    /// <summary>Контейнер; отсутствует у "сырых" транспортов (RTSP)</summary>
    public StreamContainer? Container { get; set; }

    /// <summary>
    /// Относительный путь эндпоинта, например /mse/webm/ch0 или /ch0. Схему/host/порт
    /// клиент подставляет из GET /api/v1/server/endpoints по значению Transport    
    /// </summary>
    public string Path { get; set; } = "";

    /// <summary>
    /// Треки, которые способ может отдать (индексы и кодеки); 
    /// набор треков клиент выбирает параметром ?tracks= при подключении
    /// </summary>
    public IReadOnlyList<PlaybackTrackResponse> Tracks { get; set; } = [];
}

/// <summary>Один трек, доступный через конкретный способ доставки.</summary>
public sealed class PlaybackTrackResponse
{
    public int Index { get; set; }

    public MediaType MediaType { get; set; }

    public CodecType CodecType { get; set; }

    // RFC 6381-строка для пробы isTypeSupported на клиенте. null - кодек неизвестен
    // (вариант используется как запасной).
    public string? CodecHint { get; set; }
}
