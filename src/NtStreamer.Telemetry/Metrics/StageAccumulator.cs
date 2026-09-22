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

    /// <summary>
    /// Момент последнего события по этой ячейке — база для TTL-выселения «мёртвых» стадий.
    /// Пример: выключили транскодирование → decode/encode перестают получать события, и их надо
    /// убрать из снимка, а не показывать замороженными.
    /// </summary>
    public DateTime LastActivityUtc { get; private set; } = DateTime.UtcNow;

    // Замеры латентности в скользящем окне: пара (когда замерили, сколько длилось) в тиках
    // Stopwatch. avg/min/max считаются только по записям внутри окна — метрика отражает недавнее
    // состояние, а не всю историю. Старые записи отбрасываются при добавлении и при снятии снимка.
    private readonly long _latencyWindowTicks;
    private readonly Queue<(long AtTicks, long DurationTicks)> _latency = new();

    public StageAccumulator(int trackIndex, MetricsStage stage, TelemetryConfig config)
    {
        _trackIndex = trackIndex;
        _stage = stage;
        // Битрейт считается в шкале Stopwatch, т.к. timestamp'ы событий — тики Stopwatch.
        _bitrate = new BitrateCalculator(
            config.BitrateWindowSeconds, config.BitrateEwmaAlpha,
            ticksPerSecond: StopwatchTicksPerSecond);

        var windowSeconds = Math.Max(0.1, config.LatencyWindowSeconds);
        _latencyWindowTicks = (long)(windowSeconds * StopwatchTicksPerSecond);
    }

    public long TotalItems => _items;
    public long TotalBytes => _bytes;
    public double Bitrate => _bitrate.GetBitrate();

    /// <summary>Прошёл элемент (пакет/кадр): +1 к счётчику, +bytes к объёму и в расчёт битрейта.</summary>
    public void Throughput(int bytes)
    {
        LastActivityUtc = DateTime.UtcNow;
        _items++;
        _bytes += bytes;
        _bitrate.RecordPacket(Stopwatch.GetTimestamp(), bytes);
    }

    /// <summary>Прошёл элемент с известной длительностью операции (read/encode/receive).</summary>
    public void ThroughputWithLatency(int bytes, long durationTicks)
    {
        Throughput(bytes);
        AddLatency(durationTicks);
    }

    /// <summary>Операция с длительностью, но без байтов (decode): +1 к счётчику и замер времени.</summary>
    public void Latency(long durationTicks)
    {
        LastActivityUtc = DateTime.UtcNow;
        _items++;
        AddLatency(durationTicks);
    }

    /// <summary>Добавить только замер длительности, не трогая счётчик элементов (items учтён отдельно).</summary>
    public void AddLatencyOnly(long durationTicks)
    {
        LastActivityUtc = DateTime.UtcNow;
        AddLatency(durationTicks);
    }

    /// <summary>Зафиксировать ошибки/пропуски/дропы стадии (нарастающий итог).</summary>
    public void Error(int count)
    {
        LastActivityUtc = DateTime.UtcNow;
        _errors += count;
    }

    private void AddLatency(long durationTicks)
    {
        if (durationTicks < 0)
            durationTicks = 0;
        var now = Stopwatch.GetTimestamp();
        _latency.Enqueue((now, durationTicks));
        TrimLatency(now);
    }

    /// <summary>Выбросить замеры латентности, выпавшие за пределы окна относительно <paramref name="nowTicks"/>.</summary>
    private void TrimLatency(long nowTicks)
    {
        var cutoff = nowTicks - _latencyWindowTicks;
        while (_latency.TryPeek(out var head) && head.AtTicks < cutoff)
            _latency.Dequeue();
    }

    /// <summary>Снять иммутабельный снимок ячейки: длительности переводятся в <see cref="TimeSpan"/>.</summary>
    public StageTrackMetrics ToMetrics()
    {
        // На снятии снимка чистим окно ещё раз: если по стадии давно не было замеров, старые
        // записи не должны «висеть» и искажать avg/min/max.
        TrimLatency(Stopwatch.GetTimestamp());

        TimeSpan avg = TimeSpan.Zero, min = TimeSpan.Zero, max = TimeSpan.Zero;
        if (_latency.Count > 0)
        {
            long sum = 0, minTicks = long.MaxValue, maxTicks = 0;
            foreach (var (_, duration) in _latency)
            {
                sum += duration;
                if (duration < minTicks) minTicks = duration;
                if (duration > maxTicks) maxTicks = duration;
            }
            avg = FromStopwatchTicks(sum / (double)_latency.Count);
            min = FromStopwatchTicks(minTicks);
            max = FromStopwatchTicks(maxTicks);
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
