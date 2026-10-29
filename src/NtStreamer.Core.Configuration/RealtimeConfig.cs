namespace NtStreamer.Core.Configuration;

/// <summary>Настройки push-уведомлений.</summary>
public class RealtimeConfig
{
    /// <summary>
    /// Окно склейки изменений канала: серия операций (сохранение, attach, треки) превращается
    /// в одно событие с финальным состоянием. 0 - отправлять сразу.
    /// </summary>
    public int ChannelChangeDebounceMs { get; set; } = 200;
}
