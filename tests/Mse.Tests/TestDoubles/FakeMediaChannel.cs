using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Простейший double <see cref="IMediaChannel"/>. Тесты подключают подписчиков напрямую
/// (через <see cref="IMediaSubscriber.Deliver"/>/<see cref="IMediaSubscriber.DeliverSnapshot"/>),
/// так что <see cref="Subscribe"/>/<see cref="Unsubscribe"/> лишь ведут список, а пакеты
/// никуда не раздают.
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
