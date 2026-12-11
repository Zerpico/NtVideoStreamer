using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Application.Delivery;

/// <summary>Трек, который способ доставки реально отдаст в потоке (для /playback).</summary>
public sealed record DeliveryTrack(int Index, MediaType MediaType, CodecType CodecType);

/// <summary>
/// Один способ воспроизведения канала. Path - относительный путь эндпоинта; локальный адрес
/// строится клиентом от выбранного server base URL. Внешние ссылки используют endpoints API.
/// Tracks - какие треки способ может отдать;
/// клиент сам выбирает поднабор (REST-путь базовый, выбор - параметр ?tracks=).
/// </summary>
public sealed record DeliveryOption(
    string Id,
    StreamTransport Transport,
    StreamContainer? Container,
    string Path,
    IReadOnlyList<DeliveryTrack> Tracks);

/// <summary>
/// Итог проверки канала для конкретного контейнера с учётом набора треков клиента. TrackIndices -
/// фактический (пересечённый с возможностями контейнера) набор для муксера; одинаковые наборы
/// делят один экземпляр.
/// </summary>
public sealed record DeliveryClassification(
    IMseMuxerFactory? Factory,
    bool HasDeliverable,
    IReadOnlyList<CodecType> UnsupportedCodecs,
    IReadOnlyList<int> TrackIndices);

/// <summary>
/// Каталог способов доставки. Единственное место, где сопоставляются треки канала и возможности
/// сервера - HTTP-слой и подписчики не знают ни одного кодека.
/// </summary>
public interface IStreamDeliveryCatalog
{
    /// <summary>Все способы, которыми можно смотреть канал (для REST /playback).</summary>
    IReadOnlyList<DeliveryOption> GetOptionsFor(IMediaChannel channel);

    /// <summary>MSE-муксер по контейнеру либо null.</summary>
    IMseMuxerFactory? ResolveMuxer(StreamContainer container);

    /// <summary>
    /// Может ли сервер отдать выбранные треки в указанном контейнере и какие кодеки не поддержаны
    /// (для понятного сообщения клиенту). selection = null означает "все доставляемые треки".
    /// </summary>
    DeliveryClassification Classify(IMediaChannel channel, StreamContainer container, TrackSelection? selection = null);
}
