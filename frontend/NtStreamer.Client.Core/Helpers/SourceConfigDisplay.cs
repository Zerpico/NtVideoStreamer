using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

/// <summary>Человекочитаемые подписи источников и статусов каналов; порт из старого web UI.</summary>
public static class SourceConfigDisplay
{
    public static string GetSourceTypeLabel(SourceConfig? source)
    {
        return source switch
        {
            FileSourceConfig => "File",
            GeneratorSourceConfig => "Generator",
            _ => "-"
        };
    }

    public static string GetPatternLabel(FrameGeneratorType pattern)
    {
        return pattern switch
        {
            FrameGeneratorType.TvTest => "ТВ-полосы",
            FrameGeneratorType.MovingBall => "Движущийся мяч",
            FrameGeneratorType.ScrollingBars => "Движущиеся полосы",
            FrameGeneratorType.Checkerboard => "Шахматы",
            _ => "Прямоугольники"
        };
    }

    /// <summary>
    /// Подпись кодека для человека: <c>H264</c> - это H.264, <c>MPEG2VIDEO</c> - MPEG-2. Используется
    /// там, где кодек выбирается списком (генератор, перекодирование).
    /// </summary>
    public static string GetCodecLabel(CodecType codec)
    {
        return codec switch
        {
            CodecType.H264 => "H.264",
            CodecType.HEVC => "H.265 / HEVC",
            CodecType.VVC => "H.266 / VVC",
            CodecType.MPEG1VIDEO => "MPEG-1",
            CodecType.MPEG2VIDEO => "MPEG-2",
            CodecType.MPEG4 => "MPEG-4",
            CodecType.VP8 => "VP8",
            CodecType.VP9 => "VP9",
            CodecType.AV1 => "AV1",
            CodecType.MJPEG => "MJPEG",
            CodecType.AAC => "AAC",
            CodecType.OPUS => "Opus",
            CodecType.VORBIS => "Vorbis",
            CodecType.MP3 => "MP3",
            CodecType.MP2 => "MP2",
            CodecType.FLAC => "FLAC",
            CodecType.AC3 => "AC-3",
            CodecType.EAC3 => "E-AC-3",
            _ => codec.ToString()
        };
    }

    public static string GetStatusText(ChannelInfoResponse channel)
    {
        return channel switch
        {
            { Enabled: true, IsActive: true } => "Активен",
            { Enabled: true } => "Запускается",
            { Enabled: false } => "Выключен",
            _ => "-"
        };
    }
}