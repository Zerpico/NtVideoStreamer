using NtStreamer.Core.Abstractions;

namespace Rtmp.Tests.TestDoubles;

internal sealed class FakeChannelRegistry : IChannelRegistry
{
    private readonly Dictionary<string, IMediaChannel> _channels = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? ChannelRemoved;

    public void Add(IMediaChannel channel) => _channels[channel.Path] = channel;

    public IMediaChannel? TryGetChannel(string path) => _channels.GetValueOrDefault(path);

    public Task<IMediaChannel> WaitForProducerAsync(string path, TimeSpan timeout, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public void Remove(string path)
    {
        _channels.Remove(path);
        ChannelRemoved?.Invoke(path);
    }
}
