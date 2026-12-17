using System.Threading.Channels;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Dash.Tests;

internal sealed class TestPacketReader : IMediaPacketReader
{
    private readonly Channel<PooledMediaPacket> _packets = Channel.CreateUnbounded<PooledMediaPacket>();

    public void Add(PooledMediaPacket packet) => _packets.Writer.TryWrite(packet);

    public MediaPacketReadResult TryRead(out PooledMediaPacket? packet) =>
        _packets.Reader.TryRead(out packet)
            ? MediaPacketReadResult.Packet
            : MediaPacketReadResult.Empty;

    public long DroppedPackets => 0;

    public async ValueTask WaitForDataAsync(CancellationToken cancellationToken = default) =>
        await _packets.Reader.WaitToReadAsync(cancellationToken);

    public void Dispose()
    {
        _packets.Writer.TryComplete();
        while (_packets.Reader.TryRead(out var packet))
            packet.ReleaseReference();
    }
}

internal sealed class FakeDashChannel : IMediaChannel
{
    private readonly List<MediaTrack> _tracks;
    private readonly List<(IMediaSubscriber Subscriber, TestPacketReader Reader)> _subscribers = new();

    public FakeDashChannel(string path, params MediaTrack[] tracks)
    {
        Path = path;
        _tracks = tracks.ToList();
    }

    public string Path { get; }
    public IReadOnlyList<MediaTrack> Tracks => _tracks;
    public int SubscriberCount => _subscribers.Count;

    public MediaTrack? GetTrackById(string trackId) =>
        _tracks.FirstOrDefault(track => track.TrackId == trackId);

    public MediaTrack? GetTrackByIndex(int index) =>
        _tracks.FirstOrDefault(track => track.Index == index);

    public void Subscribe(IMediaSubscriber subscriber)
    {
        var reader = new TestPacketReader();
        _subscribers.Add((subscriber, reader));
        subscriber.StartReading(reader);
    }

    public void Unsubscribe(IMediaSubscriber subscriber)
    {
        var index = _subscribers.FindIndex(item => ReferenceEquals(item.Subscriber, subscriber));
        if (index >= 0)
            _subscribers.RemoveAt(index);
    }

    public void Publish(PooledMediaPacket packet)
    {
        foreach (var item in _subscribers.ToArray())
            item.Reader.Add(packet);
    }
}
