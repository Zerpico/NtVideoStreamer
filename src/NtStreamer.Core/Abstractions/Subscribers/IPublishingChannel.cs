using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IPublishingChannel
{
    /// <summary>
    /// Объявить треки продьюсера до первой публикации. Одноразово: повторный вызов - исключение.
    /// Пока треки не объявлены, канал не активен.
    /// </summary>
    void InitializeTracks(IReadOnlyList<MediaTrack> tracks);

    /// <summary>
    /// Публикует пакет в канал и забирает его ссылку. Пакет необъявленного трека
    /// отбрасывается с предупреждением: ошибка продьюсера не должна останавливать канал.
    /// </summary>
    void Publish(PooledMediaPacket packet);
}
