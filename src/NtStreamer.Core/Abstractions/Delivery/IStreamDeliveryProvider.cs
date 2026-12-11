using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Core.Abstractions.Delivery;

/// <summary>
/// Способ доставки потока канала: транспорт/контейнер и какие кодеки реально доставляет.
/// Muxer'ы (fMP4/WebM) - частный случай; RTSP, HTTP-MJPEG, WebRTC - другие провайдеры.
/// Эндпоинты и каталог не знают про конкретные кодеки: добавление кодека или нового способа
/// доставки не требует правок в HTTP-слое
/// </summary>
public interface IStreamDeliveryProvider
{
    /// <summary> Id способа: "mse-fmp4", "mse-webm", "rtsp", etc. </summary>
    string Id { get; }

    /// <summary> Транспорт доставки </summary>
    StreamTransport Transport { get; }

    /// <summary> Контейнер; null - без контейнера (RTSP и прочие сырые) </summary>
    StreamContainer? Container { get; }

    /// <summary>Умеет ли этот способ доставить данный трек (по кодеку).</summary>
    bool CanDeliver(MediaTrack track);

    /// <summary>
    /// Относительный путь эндпоинта канала (начинается с "/"), напр. /mse/webm/ch0 или /ch0.
    /// Без схемы/host/порта: абсолютный адрес клиент собирает сам
    /// </summary>
    string BuildPath(string channelPath);
}
