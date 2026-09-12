using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Delivery;

/// <summary>Трек, который способ доставки реально отдаст в потоке (для /playback).</summary>
public sealed record DeliveryTrack(int Index, MediaType MediaType, CodecType CodecType);

/// <summary>
/// Один способ воспроизведения канала. <paramref name="Path"/> — относительный путь
/// эндпоинта; схему/host/порт клиент берёт из <c>GET /api/v1/server/endpoints</c>.
/// <paramref name="Tracks"/> — какие треки канала этот способ может отдать; клиент сам
/// выбирает поднабор (REST-путь остаётся базовым, выбор — параметр <c>?tracks=</c>).
/// </summary>
public sealed record DeliveryOption(
    string Id,
    string Transport,
    string? Container,
    string Path,
    IReadOnlyList<string> Codecs,
    IReadOnlyList<DeliveryTrack> Tracks);

/// <summary>
/// Итог проверки канала для конкретного контейнера с учётом выбранного клиентом набора треков.
/// <paramref name="TrackIndices"/> — фактический (уже пересечённый с возможностями контейнера)
/// набор для муксера; клиенты с одинаковым набором делят один экземпляр.
/// </summary>
public sealed record DeliveryClassification(
    IMseMuxerFactory? Factory,
    bool HasDeliverable,
    IReadOnlyList<string> UnsupportedCodecs,
    IReadOnlyList<int> TrackIndices);

/// <summary>
/// Каталог способов доставки. Единственное место, где сопоставляются треки канала и
/// возможности сервера — HTTP-слой и подписчики не знают ни одного кодека.
/// </summary>
public interface IStreamDeliveryCatalog
{
    /// <summary>Все способы, которыми можно смотреть этот канал (для REST /playback).</summary>
    IReadOnlyList<DeliveryOption> GetOptionsFor(IMediaChannel channel);

    /// <summary>MSE-муксер по имени контейнера ("fmp4"/"webm") либо null.</summary>
    IMseMuxerFactory? ResolveMuxer(string container);

    /// <summary>
    /// Может ли сервер отдать выбранные треки канала в указанном контейнере и какие кодеки
    /// не поддержаны (для понятного сообщения клиенту). <paramref name="selection"/> = null
    /// означает «все доставляемые треки» (обратная совместимость).
    /// </summary>
    DeliveryClassification Classify(IMediaChannel channel, string container, TrackSelection? selection = null);
}
