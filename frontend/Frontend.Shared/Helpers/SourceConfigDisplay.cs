using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Helpers;

public static class SourceConfigDisplay
{
    public static string GetSourceType(SourceConfig? source)
    {
        return source switch
        {
            FileSourceConfig => "file",
            GeneratorSourceConfig => "generator",
            _ => "file"
        };
    }

    public static string GetSourceTypeLabel(SourceConfig? source)
    {
        return source switch
        {
            FileSourceConfig => "File",
            GeneratorSourceConfig => "Generator",
            _ => "—"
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
            _ => "—"
        };
    }

    public static string GetStatusClass(ChannelInfoResponse channel)
    {
        return channel switch
        {
            { Enabled: true, IsActive: true } => "status-badge--active",
            { Enabled: true } => "status-badge--starting",
            _ => "status-badge--off"
        };
    }

    public static string GetProtocolColor(string protocol)
    {
        return protocol.ToLowerInvariant() switch
        {
            "rtsp" => "green",
            "rtmp" => "orange",
            "webrtc" => "blue",
            _ => "default"
        };
    }

    public static string GetTrackTypeColor(string mediaType)
    {
        return mediaType switch
        {
            "Video" => "blue",
            "Audio" => "green",
            _ => "default"
        };
    }
}
