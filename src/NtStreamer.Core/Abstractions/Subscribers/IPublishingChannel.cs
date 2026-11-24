using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IPublishingChannel
{
    /// <summary>
    /// Публикует пакет в канал и забирает его ссылку. Пакет необъявленного трека
    /// отбрасывается с предупреждением: ошибка продьюсера не должна останавливать канал.
    /// </summary>
    void Publish(PooledMediaPacket packet);
}
