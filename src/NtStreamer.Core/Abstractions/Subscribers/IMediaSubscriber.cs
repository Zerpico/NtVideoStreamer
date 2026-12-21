using System;
using System.Collections.Generic;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IMediaSubscriber : ISubscriberIdentity, IDisposable
{
    IReadOnlyCollection<int> SubscribedTrackIndices { get; }

    MediaSubscriberStartupMode StartupMode => MediaSubscriberStartupMode.LatestKeyFrame;

    /// <summary>
    /// Запускает независимое чтение пакетов канала. Метод не должен обрабатывать
    /// пакеты синхронно; владение reader передаётся подписчику.
    /// </summary>
    void StartReading(IMediaPacketReader reader);
}
