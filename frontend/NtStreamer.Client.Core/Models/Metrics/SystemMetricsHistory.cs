using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>
/// Клиентский буфер истории системных метрик за скользящее окно (по умолчанию 30 snapshots).
/// Сервер отдаёт снимки по SignalR, а историю для графиков копим здесь.
/// Ряды разделены по смыслу: ресурсы машины (CPU/память), ресурсы процесса и загрузка каждого GPU
/// по движкам (серия = движок). Исчезнувшие GPU вычищаются, чтобы буфер не рос.
/// </summary>
public sealed class SystemMetricsHistory
{
    private readonly int _capacity;
    private readonly RingSeries _machineCpu;
    private readonly RingSeries _machineMemory;
    private readonly RingSeries _processCpu;
    private readonly RingSeries _processMemory;
    private readonly RingSeries _netReceived;
    private readonly RingSeries _netSent;

    // "gpuId::engine" -> ряд загрузки (0..100%).
    private readonly Dictionary<string, RingSeries> _gpu = new(StringComparer.Ordinal);

    public SystemMetricsHistory(int capacity = 30)
    {
        _capacity = Math.Max(2, capacity);
        _machineCpu = new RingSeries(_capacity);
        _machineMemory = new RingSeries(_capacity);
        _processCpu = new RingSeries(_capacity);
        _processMemory = new RingSeries(_capacity);
        _netReceived = new RingSeries(_capacity);
        _netSent = new RingSeries(_capacity);
    }

    /// <summary>Добавить точку с локальным временем (REST/совместимый вызов).</summary>
    public void Append(SystemMetricsResponse metrics) => Append(metrics, DateTimeOffset.UtcNow);

    /// <summary>Добавить snapshot, используя время формирования, переданное сервером.</summary>
    public void Append(SystemMetricsResponse metrics, DateTimeOffset capturedAtUtc)
    {
        long ts = capturedAtUtc.ToUnixTimeMilliseconds();

        // Машина.
        _machineCpu.Add(ts, Math.Round(metrics.Cpu.UsagePercent, 1));
        _machineMemory.Add(ts, Math.Round(metrics.Memory.UsedBytes / 1_000_000.0, 1));

        // Процесс.
        _processCpu.Add(ts, Math.Round(metrics.Process.CpuUsagePercent, 1));
        _processMemory.Add(ts, Math.Round(metrics.Process.WorkingSetBytes / 1_000_000.0, 1));

        // Сеть - сумма по всем устройствам, в мегабитах/с (как принято для полосы пропускания).
        double received = 0, sent = 0;
        foreach (NetworkMetricsResponse iface in metrics.Network)
        {
            received += iface.ReceivedBytesPerSec;
            sent += iface.SentBytesPerSec;
        }

        _netReceived.Add(ts, FormatHelpers.ToMbps(received * 8));
        _netSent.Add(ts, FormatHelpers.ToMbps(sent * 8));

        // GPU: серия на каждый движок, в процентах.
        var aliveGpu = new HashSet<string>(StringComparer.Ordinal);
        foreach (GpuMetricsResponse gpu in metrics.Gpu)
        {
            foreach (GpuEngineUsageResponse usage in gpu.Utilization)
            {
                var key = GpuSeriesKey(gpu.Id, usage.Engine.ToString());
                aliveGpu.Add(key);
                if (!_gpu.TryGetValue(key, out RingSeries? series))
                {
                    series = new RingSeries(_capacity);
                    _gpu[key] = series;
                }

                series.Add(ts, Math.Round(usage.Utilization * 100.0, 1));
            }
        }

        // Вычистить GPU/движки, исчезнувшие из снимка.
        if (_gpu.Count != aliveGpu.Count)
        {
            var dead = _gpu.Keys.Where(k => !aliveGpu.Contains(k)).ToList();
            foreach (var key in dead)
            {
                _gpu.Remove(key);
            }
        }
    }

    /// <summary>Сбросить все ряды (например, когда страница скрыта) - освобождает память.</summary>
    public void Clear()
    {
        _machineCpu.Clear();
        _machineMemory.Clear();
        _processCpu.Clear();
        _processMemory.Clear();
        _netReceived.Clear();
        _netSent.Clear();
        _gpu.Clear();
    }

    /// <summary>Загрузка CPU машины, % - одна серия.</summary>
    public IReadOnlyList<ChartPoint> MachineCpu()
    {
        return _machineCpu.ToPoints("cpu");
    }

    /// <summary>Память машины, МБ - одна серия.</summary>
    public IReadOnlyList<ChartPoint> MachineMemory()
    {
        return _machineMemory.ToPoints("memory");
    }

    /// <summary>Загрузка CPU процесса, % - одна серия.</summary>
    public IReadOnlyList<ChartPoint> ProcessCpu()
    {
        return _processCpu.ToPoints("cpu");
    }

    /// <summary>Память процесса (working set), МБ - одна серия.</summary>
    public IReadOnlyList<ChartPoint> ProcessMemory()
    {
        return _processMemory.ToPoints("memory");
    }

    /// <summary>Сетевой трафик за окно, две серии: received / sent (Mbps).</summary>
    public IReadOnlyList<ChartPoint> Network()
    {
        return _netReceived.ToPoints("received").Concat(_netSent.ToPoints("sent")).ToList();
    }

    /// <summary>
    /// Загрузка одного GPU за окно (%), мульти-серия по движкам (general/encode/decode/...).
    /// Пустой список, если по этому GPU ещё нет истории.
    /// </summary>
    public IReadOnlyList<ChartPoint> GpuUtilization(string gpuId)
    {
        var prefix = gpuId + "::";
        var result = new List<ChartPoint>();
        foreach ((var key, RingSeries series) in _gpu)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                result.AddRange(series.ToPoints(key[prefix.Length..]));
            }
        }

        return result;
    }

    private static string GpuSeriesKey(string gpuId, string engine)
    {
        return gpuId + "::" + engine;
    }
}
