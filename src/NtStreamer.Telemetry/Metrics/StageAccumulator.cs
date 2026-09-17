using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Telemetry.Configuration;
using NtStreamer.Telemetry.Diagnostics;
using System.Diagnostics;

namespace NtStreamer.Telemetry.Metrics;

/// <summary>
/// Накопитель метрик одной ячейки <c>(трек, стадия)</c>: пропускная способность
/// (items/bytes/bitrate), латентность (count/sum/min/max длительностей) и ошибки. Живёт только
/// внутри цикла агрегатора (single reader), поэтому без блокировок. Длительности хранятся в
/// сырых тиках Stopwatch и переводятся в <see cref="TimeSpan"/> при снятии снимка.
/// </summary>
internal sealed class StageAccumulator
{
    private static readonly double StopwatchTicksPerSecond = Stopwatch.Frequency;

    private readonly int _trackIndex;
    private readonly MetricsStage _stage;
    private readonly BitrateCalculator _bitrate;

    private long _items;
    private long _bytes;
    private long _errors;

    private long _latencyCount;
    private long _latencySumTicks;
    private long _latencyMinTicks = long.MaxValue;
    private long _latencyMaxTicks;

    public StageAccumulator(int trackIndex, MetricsStage stage, TelemetryConfig config)
    {
        _trackIndex = trackIndex;
        _stage = stage;
        // Битрейт считается в шкале Stopwatch, т.к. timestamp'ы событий — тики Stopwatch.
        _bitrate = new BitrateCalculator(
            config.BitrateWindowSeconds, config.BitrateMinSamples, config.BitrateEwmaAlpha,
            ticksPerSecond: StopwatchTicksPerSecond);
    }

    public long TotalItems => _items;
    public long TotalBytes => _bytes;
    public double Bitrate => _bitrate.GetBitrate();

    /// <summary>Прошёл элемент (пакет/кадр): +1 к счётчику, +bytes к объёму и в расчёт битрейта.</summary>
    public void Throughput(int bytes, TelemetryConfig config)
    {
        _items++;
        _bytes += bytes;
        if (config.Enabled)
            _bitrate.RecordPacket(Stopwatch.GetTimestamp(), bytes);
    }

    /// <summary>Прошёл элемент с известной длительностью операции (read/encode/receive).</summary>
    public void ThroughputWithLatency(int bytes, long durationTicks, TelemetryConfig config)
    {
        Throughput(bytes, config);
        AddLatency(durationTicks);
    }

    /// <summary>Операция с длительностью, но без байтов (decode): +1 к счётчику и замер времени.</summary>
    public void Latency(long durationTicks)
    {
        _items++;
        AddLatency(durationTicks);
    }

    /// <summary>Добавить только замер длительности, не трогая счётчик элементов (items учтён отдельно).</summary>
    public void AddLatencyOnly(long durationTicks) => AddLatency(durationTicks);

    /// <summary>Зафиксировать ошибки/пропуски/дропы стадии (нарастающий итог).</summary>
    public void Error(int count) => _errors += count;

    private void AddLatency(long durationTicks)
    {
        if (durationTicks < 0)
            durationTicks = 0;
        _latencyCount++;
        _latencySumTicks += durationTicks;
        if (durationTicks < _latencyMinTicks)
            _latencyMinTicks = durationTicks;
        if (durationTicks > _latencyMaxTicks)
            _latencyMaxTicks = durationTicks;
    }

    /// <summary>Снять иммутабельный снимок ячейки: длительности переводятся в <see cref="TimeSpan"/>.</summary>
    public StageTrackMetrics ToMetrics()
    {
        TimeSpan avg = TimeSpan.Zero, min = TimeSpan.Zero, max = TimeSpan.Zero;
        if (_latencyCount > 0)
        {
            avg = FromStopwatchTicks(_latencySumTicks / (double)_latencyCount);
            min = FromStopwatchTicks(_latencyMinTicks);
            max = FromStopwatchTicks(_latencyMaxTicks);
        }

        return new StageTrackMetrics
        {
            TrackIndex = _trackIndex,
            Stage = _stage,
            TotalItems = _items,
            TotalBytes = _bytes,
            Bitrate = _bitrate.GetBitrate(),
            AvgDuration = avg,
            MinDuration = min,
            MaxDuration = max,
            Errors = _errors
        };
    }

    private static TimeSpan FromStopwatchTicks(double ticks) =>
        TimeSpan.FromSeconds(ticks / StopwatchTicksPerSecond);
}
