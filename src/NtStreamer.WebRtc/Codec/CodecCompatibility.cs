using NtStreamer.Core.Models;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace NtStreamer.WebRtc.Codec;

public static class CodecCompatibility
{
    public static bool IsSupported(MediaTrack track)
    {
        return TryGetFormat(track, out _);
    }

    public static bool TryGetFormat(MediaTrack track, out SDPAudioVideoMediaFormat format)
    {
        format = default;

        return track switch
        {
            VideoTrack video => TryGetVideoFormat(video, out format),
            AudioTrack audio => TryGetAudioFormat(audio, out format),
            _ => false
        };
    }

    private static bool TryGetVideoFormat(VideoTrack track, out SDPAudioVideoMediaFormat format)
    {
        format = track.CodecType switch
        {
            CodecType.H264 => new SDPAudioVideoMediaFormat(SDPMediaTypesEnum.video, 96, "H264", 90000, 1, "packetization-mode=1"),
            CodecType.VP8 => new SDPAudioVideoMediaFormat(SDPMediaTypesEnum.video, 98, "VP8", 90000, 1, ""),
            CodecType.VP9 => new SDPAudioVideoMediaFormat(SDPMediaTypesEnum.video, 99, "VP9", 90000, 1, ""),
            CodecType.HEVC => new SDPAudioVideoMediaFormat(SDPMediaTypesEnum.video, 100, "H265", 90000, 1, ""),
            CodecType.AV1 => new SDPAudioVideoMediaFormat(SDPMediaTypesEnum.video, 101, "AV1", 90000, 1, ""),
            _ => default
        };

        return format.ID != 0;
    }

    private static bool TryGetAudioFormat(AudioTrack track, out SDPAudioVideoMediaFormat format)
    {
        format = track.CodecType switch
        {
            CodecType.OPUS => new SDPAudioVideoMediaFormat(SDPMediaTypesEnum.audio, 111, "opus", 48000, 2, "minptime=10;useinbandfec=1"),
            CodecType.PCM_ALAW => new SDPAudioVideoMediaFormat(SDPWellKnownMediaFormatsEnum.PCMA),
            CodecType.PCM_MULAW => new SDPAudioVideoMediaFormat(SDPWellKnownMediaFormatsEnum.PCMU),
            CodecType.ADPCM_G722 => new SDPAudioVideoMediaFormat(SDPWellKnownMediaFormatsEnum.G722),
            _ => default
        };

        return format.ID != 0;
    }

    public static IReadOnlyList<MediaTrack> GetCompatibleTracks(IReadOnlyList<MediaTrack> tracks)
    {
        return tracks.Where(IsSupported).ToList();
    }

    public static string? GetUnsupportedCodecMessage(MediaTrack track)
    {
        if (IsSupported(track))
            return null;

        return $"Codec {track.CodecType} ({track.SdpCodecName}) is not supported by WebRTC";
    }
}
