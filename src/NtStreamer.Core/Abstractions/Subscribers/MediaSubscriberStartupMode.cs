namespace NtStreamer.Core.Abstractions;

/// <summary>С какой позиции журнала начинать выдачу пакетов новому подписчику.</summary>
public enum MediaSubscriberStartupMode
{
    /// <summary>С последнего доступного ключевого кадра (минимальная задержка).</summary>
    LatestKeyFrame = 0,

    /// <summary>
    /// С начала последних трёх сохранённых keyframe-стартов (два полных GOP и текущий
    /// частичный) — snapshot для сегментации.
    /// </summary>
    Snapshot = 1
}
