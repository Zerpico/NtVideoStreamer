using System.Diagnostics;

namespace NtStreamer.Core.Tests;

/// <summary>Process-wide interval samples; CPU percentages are machine-normalized.</summary>
internal sealed class ProcessLoadMonitor : IAsyncDisposable
{
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<double> _cpu = new();
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly TimeSpan _initialCpu;
    private readonly Task _sampling;
    private int _peakThreads;
    private long _peakWorkingSet;

    public ProcessLoadMonitor()
    {
        _initialCpu = _process.TotalProcessorTime;
        _sampling = SampleAsync();
    }

    private async Task SampleAsync()
    {
        var previousCpu = _initialCpu;
        var previousTime = _elapsed.Elapsed;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                _process.Refresh();
                var now = _elapsed.Elapsed;
                var cpu = _process.TotalProcessorTime;
                _cpu.Add((cpu - previousCpu).TotalSeconds / (now - previousTime).TotalSeconds
                    / Environment.ProcessorCount * 100);
                _peakThreads = Math.Max(_peakThreads, _process.Threads.Count);
                _peakWorkingSet = Math.Max(_peakWorkingSet, _process.WorkingSet64);
                previousCpu = cpu;
                previousTime = now;
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
    }

    public async Task<string> FinishAsync()
    {
        _stop.Cancel();
        await _sampling;
        var average = (_process.TotalProcessorTime - _initialCpu).TotalSeconds
            / _elapsed.Elapsed.TotalSeconds / Environment.ProcessorCount * 100;
        _cpu.Sort();
        var p95 = _cpu.Count == 0 ? 0 : _cpu[Math.Min(_cpu.Count - 1, (int)(_cpu.Count * .95))];
        var peak = _cpu.Count == 0 ? 0 : _cpu[^1];
        return $"PROCESS cpuAvgPct={average:F2} cpuP95Pct={p95:F2} cpuPeak100msPct={peak:F2} " +
            $"samples={_cpu.Count} logicalCpu={Environment.ProcessorCount} peakThreads={_peakThreads} " +
            $"peakWorkingSetMiB={_peakWorkingSet / 1048576.0:F1}";
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await _sampling;
        _stop.Dispose();
        _process.Dispose();
    }
}
