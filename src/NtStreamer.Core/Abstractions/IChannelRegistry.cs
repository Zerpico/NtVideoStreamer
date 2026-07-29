namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Registry of media channels. Subscriber-facing view — only methods needed
/// by protocol adapters (RTSP, RTMP, WebRTC) to discover and subscribe to channels.
/// Producer-facing operations are available via <see cref="IProducerRegistry"/>.
/// </summary>
public interface IChannelRegistry
{
    event Action<string>? ChannelRemoved;

    IMediaChannel? TryGetChannel(string path);

    Task<IMediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken);
}
