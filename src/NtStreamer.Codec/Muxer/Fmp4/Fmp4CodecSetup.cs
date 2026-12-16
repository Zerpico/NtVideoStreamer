using Mp4BoxKit;
using Mp4BoxKit.Codecs;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;
using Mp4Codec = Mp4BoxKit.Codec;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Общая настройка кодеков/сэмплов для fMP4-муксеров: MSE, DASH и будущего HLS.
/// </summary>
internal static class Fmp4CodecSetup
{
    public static ReadOnlyMemory<byte> CreateConfiguration(
        MediaTrack track,
        Func<int, object?>? getSampleProcessor = null)
    {
        var parameters = track.ParameterSets;
        switch (track.CodecType)
        {
            case CodecType.H264 when GetParameterSet(parameters, 7) is { } sps &&
                                     GetParameterSet(parameters, 8) is { } pps:
                return AvcConfiguration.CreateFromSpsPps(sps, pps);
            case CodecType.HEVC when GetHevcParameterSet(parameters, 32) is { } vps &&
                                     GetHevcParameterSet(parameters, 33) is { } hsps &&
                                     GetHevcParameterSet(parameters, 34) is { } hpps:
                return HvcConfiguration.CreateFromParameterSets(vps, hsps, hpps);
            case CodecType.AAC when track is AACTrack aac && aac.AudioSpecificConfig is { } asc:
                return AacConfiguration.CreateEsdsFromAudioSpecificConfig(asc);
            case CodecType.OPUS:
                return OpusConfiguration.CreateDops(
                    (byte)Math.Clamp(track is AudioTrack opus ? opus.Channels : 2, 1, byte.MaxValue),
                    preSkip: 3840,
                    inputSampleRate: 48_000);
            case CodecType.MP3 or CodecType.MP2:
                return EsdsConfiguration.Create(
                    (byte)(track.CodecType == CodecType.MP2 ? 0x69 : 0x6B),
                    streamType: 5);
            case CodecType.VP9:
                return Vp9Configuration.CreateVpcC(
                    profile: (byte)(track is NtStreamer.Codec.Media.Vp9Track vp9 ? vp9.Profile : 0),
                    level: 31,
                    bitDepth: 8,
                    chromaSubsampling: 0,
                    videoFullRange: false);
            case CodecType.AV1:
                return new byte[] { 0x81, 0x00, 0x0C, 0x00 };
            case CodecType.MPEG2VIDEO:
                return getSampleProcessor?.Invoke(track.Index) is Mpeg2Track mpeg2 &&
                       mpeg2.DecoderSpecificInfo is { Length: > 0 } mpeg2Config
                    ? EsdsConfiguration.Create(0x61, 4, mpeg2Config)
                    : ReadOnlyMemory<byte>.Empty;
            case CodecType.MPEG4:
                return getSampleProcessor?.Invoke(track.Index) is Mpeg4Track mpeg4 &&
                       mpeg4.DecoderSpecificInfo is { Length: > 0 } mpeg4Config
                    ? EsdsConfiguration.Create(0x20, 4, mpeg4Config)
                    : ReadOnlyMemory<byte>.Empty;
            case CodecType.VVC:
                return CreateVvcConfiguration(parameters);
            default:
                return ReadOnlyMemory<byte>.Empty;
        }
    }

    public static bool CanConfigure(MediaTrack track, Func<int, object?>? getSampleProcessor = null)
    {
        var configuration = CreateConfiguration(track, getSampleProcessor);
        return track switch
        {
            VideoTrack video => video.Width > 0 && video.Height > 0 &&
                (!ConfigurationRequired(track.CodecType) || !configuration.IsEmpty),
            AudioTrack audio => audio.SampleRate > 0 && audio.Channels > 0 &&
                (track.CodecType == CodecType.AAC ||
                 !ConfigurationRequired(track.CodecType) ||
                 !configuration.IsEmpty),
            TimedTextTrack => true,
            _ => false
        };
    }

    public static Mp4Codec ToMp4Codec(CodecType codec) => codec switch
    {
        CodecType.H264 => Mp4Codec.H264,
        CodecType.HEVC => Mp4Codec.H265,
        CodecType.VVC => Mp4Codec.Vvc,
        CodecType.AV1 => Mp4Codec.Av1,
        CodecType.VP9 => Mp4Codec.Vp9,
        CodecType.MPEG2VIDEO => Mp4Codec.Mpeg2Video,
        CodecType.MPEG4 => Mp4Codec.Mpeg4Video,
        CodecType.MJPEG => Mp4Codec.Jpeg,
        CodecType.AAC => Mp4Codec.Aac,
        CodecType.OPUS => Mp4Codec.Opus,
        CodecType.MP3 => Mp4Codec.Mp3,
        CodecType.MP2 => Mp4Codec.Mpeg1Audio,
        _ => throw new NotSupportedException($"Codec {codec} cannot be written to fMP4.")
    };

    public static bool ConfigurationRequired(CodecType codec) => codec is
        CodecType.H264 or CodecType.HEVC or CodecType.VVC or CodecType.AV1 or CodecType.VP9 or
        CodecType.MPEG2VIDEO or CodecType.MPEG4 or CodecType.AAC or CodecType.OPUS or
        CodecType.MP3 or CodecType.MP2;

    public static bool DetectRandomAccess(CodecType codec, ReadOnlyMemory<byte> data)
    {
        if (codec == CodecType.H264)
            return NalUnitReader.ExtractNalus(data)
                .Any(n => !n.IsEmpty && (n.Span[0] & 0x1f) == 5);
        if (codec == CodecType.HEVC)
            return NalUnitReader.ExtractNalus(data)
                .Any(n => n.Length >= 2 && ((n.Span[0] >> 1) & 0x3f) is >= 16 and <= 21);
        if (codec == CodecType.VP9)
            return data.Length >= 4 && data.Span[1] == 0x49 &&
                data.Span[2] == 0x83 && data.Span[3] == 0x42;
        return codec is CodecType.AAC or CodecType.OPUS or CodecType.MP3 or CodecType.MP2 or CodecType.MJPEG;
    }

    private static byte[]? GetParameterSet(IReadOnlyList<byte[]> sets, int type) =>
        sets.FirstOrDefault(x => x.Length > 0 && (x[0] & 0x1f) == type);

    private static byte[]? GetHevcParameterSet(IReadOnlyList<byte[]> sets, int type) =>
        sets.FirstOrDefault(x => x.Length >= 2 && ((x[0] >> 1) & 0x3f) == type);

    private static ReadOnlyMemory<byte> CreateVvcConfiguration(IReadOnlyList<byte[]> parameterSets) =>
        parameterSets.Count == 1 && parameterSets[0].Length >= 4 && parameterSets[0][0] == 1
            ? parameterSets[0]
            : ReadOnlyMemory<byte>.Empty;
}
