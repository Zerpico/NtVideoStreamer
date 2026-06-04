namespace NtStreamer.Core.Media;

/// <summary>
/// Конфигурация канала. Используется при создании <see cref="MediaChannel"/>
/// или при подключении продьюсера, если канал ещё не существует.
/// </summary>
public sealed class MediaChannelOptions
{
    /// <summary>
    /// Сколько GOP'ов хранить в кеше для новых подписчиков.
    /// 1 — минимальная задержка, минимум памяти (рекомендуется для low-latency).
    /// 2-3 — больший буфер, новые клиенты не теряют первый кадр при «прыжках» продьюсера.
    /// </summary>
    public int CacheGops { get; init; } = 1;

    /// <summary>
    /// Максимум пакетов в кеше (защита от утечек при ошибках на стороне продьюсера).
    /// </summary>
    public int CacheMaxPackets { get; init; } = 1024;

    /// <summary>
    /// Максимальная длительность кеша в миллисекундах (time-window).
    /// Используется как fallback (например, поток только аудио) и как «жёсткий потолок».
    /// 2000-5000 мс — стандартный диапазон для low-latency live.
    /// </summary>
    public long CacheMaxDurationMs { get; init; } = 5000;

    /// <summary>
    /// Размер очереди одного подписчика (в пакетах).
    /// При переполнении старые пакеты дропаются (DropOldest), чтобы не блокировать продьюсера.
    /// </summary>
    public int SubscriberQueueCapacity { get; init; } = 512;

    /// <summary>
    /// Дефолтные настройки.
    /// </summary>
    public static MediaChannelOptions Default => new();
}
