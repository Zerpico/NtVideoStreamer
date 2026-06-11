using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Core.Media;

/// <summary>
/// Источник медиапакетов для конкретного канала (например файл, генератор,
/// pull-клиент RTSP, push-вход RTMP/RTSP).
/// Один продьюсер на один канал — это гарантируется <see cref="StreamingCore"/>.
/// </summary>
public interface IMediaProducer : IAsyncDisposable
{
    /// <summary>
    /// Путь канала, к которому хочет привязаться продьюсер (например "/live/ch0").
    /// </summary>
    string Path { get; }

    /// <summary>
    /// Треки, которые продьюсер собирается публиковать.
    /// Сообщаются ДО старта и фиксируются в <see cref="MediaChannel"/>.
    /// </summary>
    IReadOnlyList<MediaTrack> Tracks { get; }

    /// <summary>
    /// Запустить продьюсер. К моменту возврата треки уже опубликованы,
    /// и продьюсер начал (или вот-вот начнёт) пушить пакеты в канал.
    /// </summary>
    /// <param name="channel">Канал, в который надо публиковать пакеты.</param>
    Task StartAsync(MediaChannel channel, CancellationToken cancellationToken);

    /// <summary>
    /// Корректно остановить продьюсер. После этого канал освобождается
    /// и может быть привязан к новому продьюсеру.
    /// </summary>
    Task StopAsync(CancellationToken cancellationToken);
}
