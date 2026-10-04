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

    public static string GetProtocolColor(StreamTransport protocol) => protocol switch
    {
        StreamTransport.Rtsp => "green",
        StreamTransport.Rtmp => "orange",
        StreamTransport.Webrtc => "blue",
        _ => "default"
    };
}