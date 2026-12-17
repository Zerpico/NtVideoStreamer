using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Delivery.Common.Selection;

namespace NtStreamer.Delivery.Dash;

/// <summary>Выбор треков для DASH: первое поддерживаемое видео и первое аудио.</summary>
public static class DashTrackSelection
{
    public static bool CanDeliver(MediaTrack track) => Fmp4TrackSelection.CanDeliver(track);

    public static IReadOnlyList<MediaTrack> Select(IMediaChannel channel) =>
        Fmp4TrackSelection.Select(channel);

    public static IReadOnlyList<MediaTrack> Select(IReadOnlyList<MediaTrack> tracks) =>
        Fmp4TrackSelection.Select(tracks);
}
