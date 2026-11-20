using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

public sealed record TrackSummary(int? Index, string Codec, string Details, MediaType Kind)
{
    public string KindLabel => Kind switch
    {
        MediaType.Video => "Видео",
        MediaType.Audio => "Аудио",
        _ => "Дорожка"
    };

    public static TrackSummary From(TrackInfoResponse track)
    {
        return new TrackSummary(
            track.Index,
            track is GenericTrackInfoResponse && !string.IsNullOrWhiteSpace(track.SdpCodecName)
                ? track.SdpCodecName
                : track.CodecType.ToString(),
            Describe(track),
            track.MediaType);
    }

    public static TrackSummary From(MediaStreamInfoResponse stream)
    {
        return stream switch
        {
            VideoStreamInfoResponse video => new TrackSummary(
                null,
                video.Codec.ToString(),
                FormatHelpers.FormatVideoDetails(video.Width, video.Height, video.Fps),
                MediaType.Video),
            AudioStreamInfoResponse audio => new TrackSummary(
                null,
                audio.Codec.ToString(),
                FormatHelpers.FormatAudioDetails(audio.SampleRate, audio.Channels),
                MediaType.Audio),
            _ => new TrackSummary(null, stream.Codec.ToString(), "", MediaType.None)
        };
    }

    private static string Describe(TrackInfoResponse track)
    {
        return track switch
        {
            VideoTrackInfoResponse video => FormatHelpers.FormatVideoDetails(video.Width, video.Height, video.FrameRate),
            AudioTrackInfoResponse audio => FormatHelpers.FormatAudioDetails(audio.SampleRate, audio.Channels),
            _ => track.SdpCodecName
        };
    }
}
