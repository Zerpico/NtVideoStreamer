using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Медиаканал, видимый протокольным адаптерам: треки, подписка, метаданные
/// </summary>
public interface IMediaChannel
{
    string Path { get; }
    IReadOnlyList<MediaTrack> Tracks { get; }
    int SubscriberCount { get; }

    MediaTrack? GetTrackById(string trackId);
    MediaTrack? GetTrackByIndex(int index);

    void Subscribe(IMediaSubscriber subscriber);
    void Unsubscribe(IMediaSubscriber subscriber);
}
