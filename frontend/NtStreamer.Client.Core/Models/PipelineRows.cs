using NtStreamer.Client.Core.Helpers;

namespace NtStreamer.Client.Core.Models;

/// <summary>Режим графиков пайплайна канала: что показывать на оси Y.</summary>
public enum ChartMode
{
    Latency,
    Bitrate,
}

/// <summary>Подпись и значения одной стадии конвейера трека.</summary>
public sealed record PipelineStageRow(
    string Series,
    string Color,
    string Bitrate,
    string Latency,
    long Errors)
{
    public static PipelineStageRow From(
        string series,
        string color,
        double bitrate,
        TimeSpan avgDuration,
        long errors) => new(
            series,
            color,
            FormatHelpers.FormatBitrate(bitrate),
            FormatHelpers.FormatDuration(avgDuration),
            errors);
}

/// <summary>Трек канала: тип/кодек/параметры и строки стадий для карточки пайплайна.</summary>
public sealed record PipelineTrackRow(
    int TrackIndex,
    string Type,
    string Codec,
    string Details,
    long Errors,
    IReadOnlyList<PipelineStageRow> Stages);