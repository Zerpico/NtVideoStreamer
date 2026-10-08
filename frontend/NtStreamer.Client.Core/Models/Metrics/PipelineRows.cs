using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>Режим графиков пайплайна канала: что показывать на оси Y.</summary>
public enum ChartMode
{
    Latency,
    Bitrate
}

/// <summary>Трек канала: тип/кодек/параметры для карточки пайплайна.</summary>
public sealed record PipelineTrackRow(
    int TrackIndex,
    MediaType MediaType,
    string Type,
    CodecType Codec,
    string Details,
    long Errors);
