using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Abstractions;

/// <summary>
/// Producer-facing грань канала: то, что нужно механике привязки продьюсера, но НЕ входит в
/// узкий <see cref="IMediaChannel"/> (view для протокол-адаптеров). Помимо публикации пакетов
/// (<see cref="IPublishingChannel"/>) даёт одноразовую инициализацию треков.
/// </summary>
public interface IProducerChannel : IMediaChannel, IPublishingChannel
{
    /// <summary>
    /// Объявить треки продьюсера. Одноразово: повторный вызов — исключение (канал одноразовый
    /// по трекам). Именно поэтому detach обязан снимать канал из реестра.
    /// </summary>
    void InitializeTracks(IReadOnlyList<MediaTrack> tracks);
}
