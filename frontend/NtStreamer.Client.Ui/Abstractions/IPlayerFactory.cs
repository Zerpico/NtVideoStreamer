using System.Collections.Generic;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.Abstractions;

/// <summary>
/// Фабрика плеера конкретной платформы: какие транспорты она умеет, выбор лучшего источника
/// из кандидатов сервера и создание сессии. Реализации живут в head-проектах (Browser, Android);
/// Desktop/iOS пока получают заглушку из <c>AddUiServices</c>.
/// </summary>
public interface IPlayerFactory
{
    /// <summary>Транспорты, которые умеет этот плеер (пустое множество - плеер не реализован).</summary>
    IReadOnlySet<StreamTransport> SupportedTransports { get; }

    /// <summary>
    /// Выбирает лучший источник из кандидатов (например, браузер проверяет MIME через
    /// MediaSource.isTypeSupported). null, если ни один источник не подходит.
    /// </summary>
    PlayerSource? Select(IEnumerable<PlayerSource> candidates);

    /// <summary>Создаёт сессию воспроизведения выбранного источника.</summary>
    IPlayerSession Create(PlayerSource source);
}
