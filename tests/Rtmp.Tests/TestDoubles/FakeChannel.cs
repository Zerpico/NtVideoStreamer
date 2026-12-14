using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Rtmp.Tests.TestDoubles;

internal sealed class FakeChannel : IMediaChannel
{
    private readonly List<IMediaSubscriber> _subscribers = new();

    public FakeChannel(string path, params MediaTrack[] tracks)
    {
        Path = path;
        Tracks = tracks;
    }

    public string Path { get; }
    public IReadOnlyList<MediaTrack> Tracks { get; }
    public int SubscriberCount => _subscribers.Count;

    public MediaTrack? GetTrackById(string trackId) => Tracks.FirstOrDefault(t => t.TrackId == trackId);

    public MediaTrack? GetTrackByIndex(int index) => Tracks.FirstOrDefault(t => t.Index == index);

    public void Subscribe(IMediaSubscriber subscriber) => _subscribers.Add(subscriber);

    public void Unsubscribe(IMediaSubscriber subscriber) => _subscribers.Remove(subscriber);
}
