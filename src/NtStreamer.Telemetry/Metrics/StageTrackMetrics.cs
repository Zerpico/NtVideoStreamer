using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Метаданные трека (кодек, тип, геометрия/параметры)
/// </summary>
public sealed class TrackInfoSnapshot
{
    public required int TrackIndex { get; init; }
    public required MediaType MediaType { get; init; }
    public required CodecType Codec { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public double FrameRate { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
}

/// <summary>
/// Посчитанные метрики одного трека на одной стадии конвейера (source/decode/encode/channel)
/// </summary>
public sealed class StageTrackMetrics
{
    public required int TrackIndex { get; init; }
    public required MetricsStage Stage { get; init; }

    // Throughput (read/receive/encode/publish)
    public long TotalItems { get; init; }        // прочитано/декодировано/закодировано/доставлено
    public long TotalBytes { get; init; }
    public double Bitrate { get; init; }          // бит/с (там, где есть байты)

    // Latency (read/decode/encode) - усреднённые в агрегаторе
    public TimeSpan AvgDuration { get; init; }
    public TimeSpan MinDuration { get; init; }
    public TimeSpan MaxDuration { get; init; }

    // Ошибки/пропуски (decode failed / encode skipped / source drops)
    public long Errors { get; init; }
}
