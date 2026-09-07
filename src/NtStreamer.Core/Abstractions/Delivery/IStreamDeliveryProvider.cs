using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Delivery;

/// <summary>
/// Способ доставки потока канала клиенту (единый источник правды о том, ЧТО и КАК сервер
/// умеет отдавать). Каждый провайдер объявляет свой транспорт/контейнер и то, какие
/// кодеки он реально доставляет. Muxer'ы (fMP4/WebM) — частные случаи; RTSP, а позже
/// HTTP-MJPEG и WebRTC — другие провайдеры.
///
/// Благодаря этой абстракции эндпоинты и каталог не знают про конкретные кодеки:
/// добавление кодека в муксер или нового способа доставки не требует правок в HTTP-слое.
/// </summary>
public interface IStreamDeliveryProvider
{
    /// <summary>Уникальный идентификатор способа: "mse-fmp4", "mse-webm", "rtsp", ...</summary>
    string Id { get; }

    /// <summary>Транспорт: "ws" | "rtsp" | "http" | "webrtc".</summary>
    string Transport { get; }

    /// <summary>Контейнер: "fmp4" | "webm"; null — контейнера нет (RTSP и прочие сырые).</summary>
    string? Container { get; }

    /// <summary>Умеет ли этот способ доставить данный трек (по его кодеку).</summary>
    bool CanDeliver(MediaTrack track);

    /// <summary>
    /// Относительный путь эндпоинта для этого канала (начинается с «/»), например
    /// <c>/mse/webm/ch0</c> или <c>/ch0</c>.
    ///
    /// Схема, host и порт сюда НЕ входят: это сетевая топология, а не свойство способа
    /// доставки. Абсолютный адрес клиент собирает сам, взяв host и порт протокола из
    /// <c>GET /api/v1/server/endpoints</c>.
    /// </summary>
    string BuildPath(string channelPath);
}
