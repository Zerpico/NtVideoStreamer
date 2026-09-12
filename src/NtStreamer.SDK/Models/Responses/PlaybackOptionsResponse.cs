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
    /// <summary>Идентификатор способа: <c>mse-fmp4</c>, <c>mse-webm</c>, <c>rtsp</c>, ...</summary>
    public string Id { get; set; } = "";

    /// <summary>Транспорт доставки.</summary>
    public StreamTransport Transport { get; set; }

    /// <summary>Контейнер; отсутствует у «сырых» транспортов (RTSP).</summary>
    public StreamContainer? Container { get; set; }

    /// <summary>
    /// Относительный путь эндпоинта, например <c>/mse/webm/ch0</c> или <c>/ch0</c>.
    /// Схему/host/порт клиент подставляет сам из <c>GET /api/v1/server/endpoints</c>
    /// по значению <see cref="Transport"/>.
    /// </summary>
    public string Path { get; set; } = "";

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

    public MediaType MediaType { get; set; }

    public CodecType CodecType { get; set; }

    /// <summary>
    /// Репрезентативная RFC 6381-строка для пробы <c>isTypeSupported</c> на клиенте.
    /// null — кодек неизвестен клиенту (вариант используется как запасной).
    /// </summary>
    public string? CodecHint { get; set; }
}
