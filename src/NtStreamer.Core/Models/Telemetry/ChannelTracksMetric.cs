using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Состав треков канала: объявляется разово при появлении (из потока пакетов его не вывести)
/// </summary>
public readonly struct ChannelTrackInfo
{
    public required int TrackIndex { get; init; }
    public required MediaType MediaType { get; init; }
    public required CodecType CodecType { get; init; }

    // Геометрия видео (0, если неизвестно/не видео).
    public int Width { get; init; }
    public int Height { get; init; }
    public double FrameRate { get; init; }

    // Параметры аудио (0, если неизвестно/не аудио).
    public int SampleRate { get; init; }
    public int Channels { get; init; }
}

public readonly struct ChannelTracksMetric : IChannelMetricEvent
{
    public required string Channel { get; init; }
    public required long TimestampTicks { get; init; }
    public required IReadOnlyList<ChannelTrackInfo> Tracks { get; init; }
}
