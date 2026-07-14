using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Core.Media;

/// <summary>
/// "Тонкая" реализация <see cref="IMediaProducer"/> для источников,
/// которые умеют пушить пакеты сами (генератор кадров, демультиплексор файла,
/// серверная push-сессия RTMP/RTSP-ANNOUNCE).
///
/// Использование:
/// <code>
/// var producer = new PushMediaProducer("/live/ch0", new[] { videoTrack, audioTrack });
/// var channel  = await streamingCore.AttachProducerAsync(producer, ct);
/// // ... в цикле декодера / генератора:
/// producer.Publish(packet);
/// </code>
///
/// Запуск/остановка — управляется самим вызывающим (например IHostedService),
/// поэтому <see cref="StartAsync"/> здесь — no-op.
/// </summary>
public sealed class PushMediaProducer : IMediaProducer
{
    private MediaChannel? _channel;
    private volatile bool _disposed;

    public PushMediaProducer(string path, IReadOnlyList<MediaTrack> tracks)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
        if (tracks.Count == 0)
            throw new ArgumentException("At least one track is required.", nameof(tracks));
    }

    public string Path { get; init; }
    public IReadOnlyList<MediaTrack> Tracks { get; }

    /// <summary> Канал, в который будем публиковать (заполняется StreamingCore). </summary>
    public MediaChannel? Channel => _channel;

    Task IMediaProducer.StartAsync(MediaChannel channel, CancellationToken cancellationToken)
    {
        _channel = channel;
        return Task.CompletedTask;
    }

    Task IMediaProducer.StopAsync(CancellationToken cancellationToken)
    {
        _channel = null;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Опубликовать пакет. Пакет должен иметь корректный <see cref="PooledMediaPacket.StreamIndex"/>,
    /// совпадающий с одним из заявленных треков. Каналу пакет передаётся «как есть»
    /// (refcount, который был на момент создания, остаётся у канала и подписчиков).
    /// </summary>
    public void Publish(PooledMediaPacket packet)
    {
        if (packet == null) throw new ArgumentNullException(nameof(packet));

        var ch = _channel;
        if (_disposed || ch == null)
        {
            packet.ReleaseReference();
            return;
        }
        ch.Publish(packet);
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        _channel = null;
        return ValueTask.CompletedTask;
    }
}
