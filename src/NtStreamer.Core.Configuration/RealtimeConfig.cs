namespace NtStreamer.Core.Configuration;

/// <summary>Настройки push-уведомлений.</summary>
public class RealtimeConfig
{
    /// <summary>
    /// Окно склейки изменений канала: серия операций (сохранение, attach, треки) превращается
    /// в одно событие с финальным состоянием. 0 - отправлять сразу.
    /// </summary>
    public int ChannelChangeDebounceMs { get; set; } = 200;

    /// <summary>Частота отправки метрик по умолчанию, когда клиент её не указал.</summary>
    public TimeSpan MetricsDefaultInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Максимум активных метрик-подписок на одно SignalR-соединение.</summary>
    public int MaxMetricsSubscriptionsPerConnection { get; set; } = 64;
}
