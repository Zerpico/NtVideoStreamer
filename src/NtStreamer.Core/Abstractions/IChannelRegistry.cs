namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Registry of media channels. Subscriber-facing view — only methods needed
/// by protocol adapters (RTSP, RTMP, WebRTC) to discover and subscribe to channels.
/// Producer-facing operations are available via <see cref="IProducerRegistry"/>.
/// </summary>
public interface IChannelRegistry
{
    event Action<string>? ChannelRemoved;
    /// <summary>
    /// Find a channel by path. Returns null if no channel exists.
    /// </summary>
    IMediaChannel? TryGetChannel(string path);

    /// <summary>
    /// Wait until a producer attaches to the path and its tracks become ready.
    /// Не создаёт канал: на выключенном/несуществующем пути ожидание просто истечёт
    /// (<see cref="OperationCanceledException"/>), а <see cref="TryGetChannel"/> продолжит
    /// отдавать null.
    /// </summary>
    Task<IMediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken);
}
