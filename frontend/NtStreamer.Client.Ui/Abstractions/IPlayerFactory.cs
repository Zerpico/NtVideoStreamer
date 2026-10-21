using System.Collections.Generic;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.Abstractions;

/// <summary>
/// Фабрика плеера конкретной платформы: какие транспорты она умеет, какой набор кандидатов
/// сможет воспроизвести и создание сессии. Реализации живут в head-проектах (Browser, Android);
/// Desktop/iOS пока получают заглушку из <c>AddUiServices</c>.
/// </summary>
public interface IPlayerFactory
{
    /// <summary>Транспорты, которые умеет этот плеер (пустое множество - плеер не реализован).</summary>
    IReadOnlySet<StreamTransport> SupportedTransports { get; }

    /// <summary>
    /// Фильтрует кандидатов под возможности платформы. null, если не подходит ни один.
    /// </summary>
    PlaybackPlan? Select(PlaybackPlan plan);

    /// <summary>Создаёт сессию воспроизведения по подготовленному плану.</summary>
    IPlayerSession Create(PlaybackPlan plan);
}
