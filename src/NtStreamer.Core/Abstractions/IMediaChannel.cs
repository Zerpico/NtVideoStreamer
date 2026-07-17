using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

/// <summary>
/// A single media channel visible to protocol adapters.
/// Exposes tracks, subscription, and channel metadata — but NOT <c>Publish</c>.
/// </summary>
public interface IMediaChannel
{
    string Path { get; }
    bool HasProducer { get; }
    IReadOnlyList<MediaTrack> Tracks { get; }
    int SubscriberCount { get; }

    MediaTrack? GetTrackById(string trackId);
    MediaTrack? GetTrackByIndex(int index);

    void Subscribe(IMediaSubscriber subscriber);
    void Unsubscribe(IMediaSubscriber subscriber);
}
