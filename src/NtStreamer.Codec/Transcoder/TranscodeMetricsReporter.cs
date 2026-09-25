using System.Diagnostics;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// Тонкий репортёр телеметрии на один трек транскодера: держит (sink, channel, trackIndex) и
/// превращает факты "декодировал/закодировал/ошибка" в события IMetricsSink. Счётчиков не ведёт,
/// только эмитит. Длительность меряется снаружи, сюда приходит готовая дельта тиков
/// </summary>
public sealed class TranscodeMetricsReporter
{
    private readonly IMetricsSink? _sink;
    private readonly string _channel;
    private readonly int _trackIndex;

    public TranscodeMetricsReporter(IMetricsSink? sink, string channel, int trackIndex)
    {
        _sink = sink;
        _channel = channel;
        _trackIndex = trackIndex;
    }

    /// <summary> Отметка монотонного таймера для замера длительности </summary>
    public static long Now => Stopwatch.GetTimestamp();

    public void Decoded(long startTicks) => _sink?.Record(new DecodeMetric
    {
        Channel = _channel,
        TrackIndex = _trackIndex,
        TimestampTicks = Stopwatch.GetTimestamp(),
        DurationTicks = Stopwatch.GetTimestamp() - startTicks
    });

    public void DecodeFailed() => _sink?.Record(new DecodeFailedMetric
    {
        Channel = _channel,
        TrackIndex = _trackIndex,
        TimestampTicks = Stopwatch.GetTimestamp()
    });

    public void Encoded(int bytes, long startTicks) => _sink?.Record(new EncodeMetric
    {
        Channel = _channel,
        TrackIndex = _trackIndex,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Bytes = bytes,
        DurationTicks = Stopwatch.GetTimestamp() - startTicks
    });

    public void EncodeSkipped() => _sink?.Record(new EncodeSkippedMetric
    {
        Channel = _channel,
        TrackIndex = _trackIndex,
        TimestampTicks = Stopwatch.GetTimestamp()
    });
}
