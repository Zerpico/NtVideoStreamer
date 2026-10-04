using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Helpers;

/// <summary>Человекочитаемые подписи кодеков; порт из старого web UI.</summary>
public static class CodecDisplay
{
    public static string GetName(CodecType codec) => codec switch
    {
        CodecType.H264 => "H.264",
        CodecType.HEVC => "H.265 (HEVC)",
        CodecType.VVC => "H.266 (VVC)",
        CodecType.VP8 => "VP8",
        CodecType.VP9 => "VP9",
        CodecType.MPEG2VIDEO => "MPEG-2",
        CodecType.MPEG4 => "MPEG-4",
        CodecType.MJPEG => "MJPEG",
        CodecType.AAC => "AAC",
        CodecType.MP3 => "MP3",
        CodecType.MP2 => "MP2",
        CodecType.OPUS => "Opus",
        CodecType.VORBIS => "Vorbis",
        CodecType.PCM_ALAW => "G.711 A-law (8 кГц, моно)",
        CodecType.PCM_MULAW => "G.711 μ-law (8 кГц, моно)",
        CodecType.ADPCM_G722 => "G.722 (16 кГц, моно)",
        CodecType.ADPCM_G726 => "G.726-32 (8 кГц, моно)",
        _ => codec.ToString(),
    };
}