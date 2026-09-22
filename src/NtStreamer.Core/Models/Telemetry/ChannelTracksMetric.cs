using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Models.Telemetry;

/// <summary>
/// Метаданные трека канала (индекс, тип медиа, кодек). Из потока пакетов их вывести нельзя,
/// поэтому канал разово объявляет состав треков отдельным событием, когда они становятся
/// известны. Это по-прежнему событие (факт «у канала такие треки»), а не регистрация с
/// жизненным циклом: агрегатор просто обогащает им свои ячейки, а если события не случилось —
/// метрики трека всё равно накопятся, только без кодека/типа.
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
