using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Bare-bones <see cref="IMediaChannel"/> double. Tests attach subscribers directly
/// (via <see cref="IMediaSubscriber.Deliver"/>/<see cref="IMediaSubscriber.DeliverSnapshot"/>),
/// so <see cref="Subscribe"/>/<see cref="Unsubscribe"/> only need to track membership,
/// not fan out packets themselves.
/// </summary>
internal sealed class FakeMediaChannel : IMediaChannel
{
    private readonly List<MediaTrack> _tracks;
    private readonly List<IMediaSubscriber> _subscribers = new();

    public FakeMediaChannel(string path, params MediaTrack[] tracks)
    {
        Path = path;
        _tracks = tracks.ToList();
    }

    public string Path { get; }
    public IReadOnlyList<MediaTrack> Tracks => _tracks;
    public int SubscriberCount => _subscribers.Count;

    public MediaTrack? GetTrackById(string trackId) => _tracks.FirstOrDefault(t => t.TrackId == trackId);
    public MediaTrack? GetTrackByIndex(int index) => _tracks.FirstOrDefault(t => t.Index == index);

    public void Subscribe(IMediaSubscriber subscriber) => _subscribers.Add(subscriber);
    public void Unsubscribe(IMediaSubscriber subscriber) => _subscribers.Remove(subscriber);
}
