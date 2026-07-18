namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Registry of media channels. Subscriber-facing view — only methods needed
/// by protocol adapters (RTSP, RTMP, WebRTC) to discover and subscribe to channels.
/// Producer-facing operations are available via <see cref="IProducerRegistry"/>.
/// </summary>
public interface IChannelRegistry
{
    /// <summary>
    /// Find a channel by path. Returns null if no channel exists.
    /// </summary>
    IMediaChannel? TryGetChannel(string path);

    /// <summary>
    /// Get or create a channel, then wait until a producer attaches and tracks become ready.
    /// </summary>
    Task<IMediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken);
}
