using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;

namespace NtStreamer.Application.Delivery;

/// <summary>
/// Один способ воспроизведения канала. <paramref name="Path"/> — относительный путь
/// эндпоинта; схему/host/порт клиент берёт из <c>GET /api/v1/server/endpoints</c>.
/// </summary>
public sealed record DeliveryOption(
    string Id,
    string Transport,
    string? Container,
    string Path,
    IReadOnlyList<string> Codecs);

/// <summary>Итог проверки канала для конкретного контейнера.</summary>
public sealed record DeliveryClassification(
    IMseMuxerFactory? Factory,
    bool HasDeliverable,
    IReadOnlyList<string> UnsupportedCodecs);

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
    /// Может ли сервер отдать канал в указанном контейнере и какие кодеки не поддержаны
    /// (для понятного сообщения клиенту).
    /// </summary>
    DeliveryClassification Classify(IMediaChannel channel, string container);
}
