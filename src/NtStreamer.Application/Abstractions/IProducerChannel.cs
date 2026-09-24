using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Abstractions;

/// <summary>
/// Producer-facing грань канала: нужна механике привязки продьюсера, но НЕ входит в узкий
/// IMediaChannel (view для протокол-адаптеров). Кроме публикации пакетов (IPublishingChannel)
/// даёт одноразовую инициализацию треков.
/// </summary>
public interface IProducerChannel : IMediaChannel, IPublishingChannel
{
    /// <summary>
    /// Объявить треки продьюсера. Одноразово: повторный вызов - исключение. Поэтому detach
    /// обязан снимать канал из реестра.
    /// </summary>
    void InitializeTracks(IReadOnlyList<MediaTrack> tracks);
}
