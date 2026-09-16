using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Delivery;

/// <summary>
/// Способ доставки «RTSP» — для внешних плееров (VLC/ffplay). Сам поток обслуживает
/// RTSP-сервер; провайдер нужен, чтобы RTSP единообразно попадал в каталог способов
/// воспроизведения вместе с MSE-муксерами.
///
/// Порт и host здесь намеренно не используются: путь относительный, а сетевой адрес
/// клиент собирает из <c>GET /api/v1/server/endpoints</c>.
/// </summary>
internal sealed class RtspDeliveryProvider : IStreamDeliveryProvider
{
    public string Id => "rtsp";
    public StreamTransport Transport => StreamTransport.Rtsp;

    /// <summary>RTSP отдаёт элементарные потоки по RTP — контейнера нет.</summary>
    public StreamContainer? Container => null;

    /// <summary>
    /// RTSP отдаёт всё, для чего есть RTP-пакетизатор. Пакетизаторы покрывают основные
    /// кодеки, а неизвестные уходят в generic-упаковку, поэтому ограничиваемся
    /// медиа-треками (видео/аудио).
    /// </summary>
    public bool CanDeliver(MediaTrack track) =>
        track.MediaType is MediaType.Video or MediaType.Audio;

    public string BuildPath(string channelPath) => $"/{channelPath.Trim('/')}";
}
