using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Delivery.Dash;

/// <summary>Выбор дорожек для DASH: первое поддерживаемое видео и первое аудио.</summary>
public static class DashTrackSelection
{
    public static bool CanDeliver(MediaTrack track) =>
        track.MediaType is MediaType.Video or MediaType.Audio &&
        StreamCodecCatalog.CanDeliver(StreamContainer.Fmp4, track.CodecType);

    public static IReadOnlyList<MediaTrack> Select(IMediaChannel channel) =>
        Select(channel.Tracks);

    public static IReadOnlyList<MediaTrack> Select(IReadOnlyList<MediaTrack> tracks)
    {
        MediaTrack? video = null;
        MediaTrack? audio = null;
        foreach (var track in tracks.OrderBy(track => track.Index))
        {
            if (video is null && track.MediaType == MediaType.Video && CanDeliver(track))
                video = track;
            else if (audio is null && track.MediaType == MediaType.Audio && CanDeliver(track))
                audio = track;
        }

        var result = new List<MediaTrack>(2);
        if (video is not null)
            result.Add(video);
        if (audio is not null)
            result.Add(audio);
        return result;
    }
}
