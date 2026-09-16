namespace NtStreamer.Application.Abstractions;

/// <summary>
/// Внутренняя (producer-facing) грань реестра каналов — то, чем пользуется механика ядра
/// (<c>ProducerRegistryService</c>), но что НЕ входит в узкий
/// <see cref="NtStreamer.Core.Abstractions.IChannelRegistry"/> для протокол-адаптеров.
/// Позволяет этим сервисам зависеть от абстракции, а не от конкретного класса реестра.
/// </summary>
public interface IChannelRegistryInternal
{
    /// <summary>Найти существующий канал или создать пустой (без треков) для указанного пути.</summary>
    IProducerChannel GetOrCreateChannel(string path);

    /// <summary>Убрать канал из реестра и освободить его (диспозит подписчиков, поднимает ChannelRemoved).</summary>
    bool RemoveChannel(string path);

    /// <summary>Убрать и освободить все каналы (остановка ядра).</summary>
    void Clear();
}
