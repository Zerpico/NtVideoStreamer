using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Delivery;

/// <summary>
/// Классический FLV несёт не больше одного видео- и одного аудиотрека.
/// Поддерживаются H.264/HEVC/VP9 и AAC/Opus/MP3/G.711 (Enhanced RTMP для H.265/VP9/Opus).
/// </summary>
public static class RtmpTrackSelection
{
    public static bool CanDeliver(MediaTrack track) => track.MediaType switch
    {
        MediaType.Video => track.CodecType is CodecType.H264 or CodecType.HEVC or CodecType.VP9,
        MediaType.Audio => track.CodecType is CodecType.AAC or CodecType.OPUS or CodecType.MP3
            or CodecType.PCM_ALAW or CodecType.PCM_MULAW,
        _ => false
    };

    public static IReadOnlyList<MediaTrack> Select(IMediaChannel channel)
    {
        MediaTrack? video = null;
        MediaTrack? audio = null;

        foreach (var track in channel.Tracks.OrderBy(track => track.Index))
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
