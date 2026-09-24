using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NtStreamer.Telemetry.Gpu.Windows.Interop;

namespace NtStreamer.Telemetry.Gpu.Windows;

/// <summary>Результат одного сбора PDH.</summary>
internal sealed class PdhGpuSample
{
    /// <summary>LUID -> (движок -> доля 0..1).</summary>
    public Dictionary<ulong, Dictionary<GpuEngine, double>> EngineUtilization { get; } = new();

    /// <summary>LUID -> использованная выделенная память, байт (по всему адаптеру).</summary>
    public Dictionary<ulong, ulong> DedicatedUsage { get; } = new();

    /// <summary>LUID -> использованная разделяемая память, байт.</summary>
    public Dictionary<ulong, ulong> SharedUsage { get; } = new();
}

/// <summary>
/// Обёртка над PDH-счётчиками GPU. Держит один открытый query и по wildcard-путям
/// читает текущий набор инстансов через PdhGetFormattedCounterArray, что позволяет
/// не пересоздавать query при появлении/исчезновении движков.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class PdhGpuQuery : IDisposable
{
    private const string CounterEngine = @"\GPU Engine(*)\Utilization Percentage";
    private const string CounterDedicated = @"\GPU Adapter Memory(*)\Dedicated Usage";
    private const string CounterShared = @"\GPU Adapter Memory(*)\Shared Usage";

    private IntPtr _query;
    private IntPtr _engineCounter;
    private IntPtr _dedicatedCounter;
    private IntPtr _sharedCounter;
    private bool _initialized;
    private long _lastCollectTimestamp;

    /// <summary>Минимальная дельта между сборами, иначе PDH отдаёт мусор для процентных счётчиков.</summary>
    private static readonly TimeSpan MinimumGap = TimeSpan.FromMilliseconds(250);

    public bool IsAvailable => _initialized;

    public bool TryInitialize(out string error)
    {
        error = string.Empty;

        // Повторная инициализация (переоткрытие после обновления драйвера): закрываем прежний query.
        Dispose();

        var status = PdhInterop.PdhOpenQuery(null, IntPtr.Zero, out _query);
        if (status != PdhInterop.ERROR_SUCCESS)
        {
            error = $"PdhOpenQuery failed (0x{status:X8}).";
            return false;
        }

        if (!TryAddCounter(CounterEngine, out _engineCounter, out error) ||
            !TryAddCounter(CounterDedicated, out _dedicatedCounter, out error) ||
            !TryAddCounter(CounterShared, out _sharedCounter, out error))
        {
            PdhInterop.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            return false;
        }

        // Первый сбор даёт базу для процентных счётчиков.
        PdhInterop.PdhCollectQueryData(_query);
        _lastCollectTimestamp = Stopwatch.GetTimestamp();
        _initialized = true;
        return true;
    }

    public async ValueTask<PdhGpuSample> CollectAsync(CancellationToken cancellationToken)
    {
        var sample = new PdhGpuSample();
        if (!_initialized)
        {
            return sample;
        }

        await WaitForMinimumGapAsync(cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        PdhInterop.PdhCollectQueryData(_query);
        _lastCollectTimestamp = Stopwatch.GetTimestamp();

        // Сначала суммируем по процессам для каждого физического движка,
        // затем для одного логического движка берём максимум по движкам.
        var perEngineInstance = new Dictionary<(ulong Luid, int EngineIndex, GpuEngine Engine), double>();

        foreach (var (name, value) in ReadCounterArray(_engineCounter))
        {
            if (!LuidUtil.TryParseEngineInstance(name, out var luid, out var engineIndex, out var engineType))
            {
                continue;
            }

            if (!TryMapEngine(engineType, out var engine))
            {
                continue;
            }

            var key = (luid, engineIndex, engine);
            perEngineInstance[key] = perEngineInstance.GetValueOrDefault(key) + value;
        }

        foreach (var ((luid, _, engine), rawPercent) in perEngineInstance)
        {
            var fraction = Math.Clamp(rawPercent / 100.0, 0.0, 1.0);
            if (!sample.EngineUtilization.TryGetValue(luid, out var engines))
            {
                engines = new Dictionary<GpuEngine, double>();
                sample.EngineUtilization[luid] = engines;
            }

            engines[engine] = Math.Max(engines.GetValueOrDefault(engine), fraction);
        }

        ReadMemory(_dedicatedCounter, sample.DedicatedUsage);
        ReadMemory(_sharedCounter, sample.SharedUsage);

        return sample;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            PdhInterop.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }

        _engineCounter = IntPtr.Zero;
        _dedicatedCounter = IntPtr.Zero;
        _sharedCounter = IntPtr.Zero;
        _initialized = false;
    }

    private async ValueTask WaitForMinimumGapAsync(CancellationToken cancellationToken)
    {
        var remaining = MinimumGap - Stopwatch.GetElapsedTime(_lastCollectTimestamp);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool TryAddCounter(string path, out IntPtr counter, out string error)
    {
        var status = PdhInterop.PdhAddEnglishCounter(_query, path, IntPtr.Zero, out counter);
        if (status != PdhInterop.ERROR_SUCCESS)
        {
            error = $"PdhAddEnglishCounter('{path}') failed (0x{status:X8}).";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static void ReadMemory(IntPtr counter, Dictionary<ulong, ulong> target)
    {
        foreach (var (name, value) in ReadCounterArray(counter))
        {
            if (!LuidUtil.TryParseMemoryInstance(name, out var luid))
            {
                continue;
            }

            var bytes = value <= 0 ? 0UL : (ulong)value;
            target[luid] = target.GetValueOrDefault(luid) + bytes;
        }
    }

    private static List<(string Name, double Value)> ReadCounterArray(IntPtr counter)
    {
        var items = new List<(string, double)>();

        uint bufferSize = 0;
        uint itemCount = 0;
        var status = PdhInterop.PdhGetFormattedCounterArray(
            counter, PdhInterop.PDH_FMT_DOUBLE, ref bufferSize, ref itemCount, IntPtr.Zero);

        if (status != PdhInterop.PDH_MORE_DATA)
        {
            // Нет инстансов либо счётчик недоступен: отдаём пустой список.
            return items;
        }

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = PdhInterop.PdhGetFormattedCounterArray(
                counter, PdhInterop.PDH_FMT_DOUBLE, ref bufferSize, ref itemCount, buffer);

            if (status != PdhInterop.ERROR_SUCCESS)
            {
                return items;
            }

            var itemSize = Marshal.SizeOf<PdhInterop.PdhFmtCounterValueItem>();
            for (uint i = 0; i < itemCount; i++)
            {
                var pointer = IntPtr.Add(buffer, (int)(i * (uint)itemSize));
                var item = Marshal.PtrToStructure<PdhInterop.PdhFmtCounterValueItem>(pointer);

                var itemStatus = item.Value.CStatus;
                if (itemStatus is not (PdhInterop.PDH_CSTATUS_VALID_DATA or PdhInterop.PDH_CSTATUS_NEW_DATA))
                {
                    continue;
                }

                var name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                items.Add((name, item.Value.DoubleValue));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return items;
    }

    /// <summary>Нормализация engtype_* к логическому движку.</summary>
    private static bool TryMapEngine(string engineType, out GpuEngine engine)
    {
        var baseName = engineType;
        var separatorIndex = engineType.IndexOf('_');
        if (separatorIndex > 0)
        {
            baseName = engineType[..separatorIndex];
        }

        switch (baseName)
        {
            case "3D":
            case "Graphics":
                engine = GpuEngine.General;
                return true;
            case "VideoEncode":
                engine = GpuEngine.Encode;
                return true;
            case "VideoDecode":
                engine = GpuEngine.Decode;
                return true;
            case "VideoProcessing":
                engine = GpuEngine.VideoProcessing;
                return true;
            case "Copy":
                engine = GpuEngine.Copy;
                return true;
            case "Compute":
                engine = GpuEngine.Compute;
                return true;
            default:
                engine = default;
                return false;
        }
    }
}
