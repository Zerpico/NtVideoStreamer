using System.Runtime.Versioning;
using NtStreamer.Telemetry.Gpu.Nvml;

namespace NtStreamer.Telemetry.Gpu.Windows;

/// <summary>
/// Windows-провайдер: DXGI (идентификация, VRAM, бюджет памяти),
/// PDH (нагрузка по движкам и память адаптера), NVML (серийник, драйвер,
/// точная память и enc/dec) и PnP/SetupAPI (версия драйвера как запасной вариант).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsGpuProvider : IGpuMetricsProvider
{
    public const string ProviderName = "windows-dxgi-pdh";

    // Порог выделенной памяти: ниже него адаптер считаем использующим ОЗУ как основную память
    // (встроенная графика с куском, зарезервированным BIOS)
    private const ulong SharedMemoryThreshold = 1UL << 30;

    private const uint NvidiaVendorId = 0x10DE;

    private static readonly HashSet<GpuEngine> PdhEngines = new()
    {
        GpuEngine.General,
        GpuEngine.Encode,
        GpuEngine.Decode,
        GpuEngine.Copy,
        GpuEngine.Compute,
        GpuEngine.VideoProcessing,
    };

    private static readonly HashSet<GpuEngine> NvmlEngines = new()
    {
        GpuEngine.General,
        GpuEngine.Encode,
        GpuEngine.Decode,
    };

    // Бэкенды пересоздаются при повторном Discover (хэндлы протухают после обновления драйвера)
    private DxgiDiscovery _dxgi = new();
    private PdhGpuQuery _pdh = new();
    private NvmlGpuBackend _nvml = new();
    private readonly List<DeviceEntry> _devices = new();
    private IReadOnlyList<WindowsVideoController> _wmi = Array.Empty<WindowsVideoController>();
    private bool _disposed;

    private sealed record DeviceEntry(GpuInfo Device, ulong Luid, string? NvmlName);

    public string Name => ProviderName;

    public IReadOnlySet<GpuEngine> SupportedEngines
    {
        get
        {
            var engines = new HashSet<GpuEngine>();
            if (_pdh.IsAvailable)
            {
                engines.UnionWith(PdhEngines);
            }

            if (_nvml.IsAvailable)
            {
                engines.UnionWith(NvmlEngines);
            }

            return engines;
        }
    }

    public ValueTask DiscoverAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _devices.Clear();

        // Переоткрываем бэкенды: прежние DXGI/NVML/PDH хэндлы могли стать невалидными
        _dxgi.Dispose();
        _dxgi = new DxgiDiscovery();
        _pdh.Dispose();
        _pdh = new PdhGpuQuery();
        _nvml.Dispose();
        _nvml = new NvmlGpuBackend();

        _dxgi.Discover();
        _wmi = WindowsVideoControllerQuery.Query();

        var usedWmi = new HashSet<WindowsVideoController>(ReferenceEqualityComparer.Instance);

        // PDH нужен для нагрузки по движкам; без него карты всё равно покажем
        _pdh.TryInitialize(out _);

        // NVML трогаем только если среди адаптеров реально есть NVIDIA
        var hasNvidiaAdapter = _dxgi.Adapters.Any(a => !a.IsSoftware && a.VendorId == NvidiaVendorId);
        var nvmlDevices = hasNvidiaAdapter && _nvml.TryOpen()
            ? _nvml.QueryAll(cancellationToken)
            : Array.Empty<NvmlDevice>();
        var usedNvml = new HashSet<string>(StringComparer.Ordinal);

        foreach (var adapter in _dxgi.Adapters)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Программные адаптеры (WARP, Basic Render, mirror) реальным GPU не являются
            if (adapter.IsSoftware)
            {
                continue;
            }

            var wmi = MatchWmi(adapter, usedWmi);
            var nvml = MatchNvml(nvmlDevices, adapter, usedNvml);

            // Для NVIDIA объём берём из NVML: он совпадает с nvidia-smi.
            var dedicated = nvml?.MemoryTotalBytes ?? adapter.DedicatedVideoMemory;
            var shared = adapter.SharedSystemMemory;
            var usesSharedMemory = dedicated < SharedMemoryThreshold && shared > dedicated;

            var device = new GpuInfo
            {
                Id = $"dxgi-luid-0x{adapter.Luid:x}",
                Name = nvml?.Name ?? adapter.Name,
                Vendor = GpuVendors.Name(adapter.VendorId),
                DriverVersion = nvml?.DriverVersion ?? wmi?.DriverVersion,
                SerialNumber = nvml?.Serial,
                DedicatedMemoryBytes = dedicated,
                SharedMemoryBytes = shared,
                UsesSharedMemory = usesSharedMemory,
                IsSoftwareAdapter = adapter.IsSoftware,
            };

            _devices.Add(new DeviceEntry(device, adapter.Luid, nvml?.Name));
        }

        return ValueTask.CompletedTask;
    }

    public async ValueTask<GpuSnapshot> SampleAsync(CancellationToken cancellationToken)
    {
        var pdh = _pdh.IsAvailable ? await _pdh.CollectAsync(cancellationToken).ConfigureAwait(false) : null;

        var nvmlByName = _nvml.IsAvailable
            ? _nvml.QueryAll(cancellationToken)
                .Where(d => d.Name is not null)
                .GroupBy(d => d.Name!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, NvmlDevice>(StringComparer.OrdinalIgnoreCase);

        var gpus = new List<GpuInfo>(_devices.Count);

        foreach (var entry in _devices)
        {
            var device = entry.Device;
            var nvml = entry.NvmlName is not null && nvmlByName.TryGetValue(entry.NvmlName, out var current)
                ? current
                : null;

            ulong? dedicatedUsed = null;
            ulong? sharedUsed = null;
            ulong? budget = null;
            ulong? reserved = null;

            if (pdh is not null)
            {
                if (pdh.DedicatedUsage.TryGetValue(entry.Luid, out var dedicated))
                {
                    dedicatedUsed = dedicated;
                }

                if (pdh.SharedUsage.TryGetValue(entry.Luid, out var shared))
                {
                    sharedUsed = shared;
                }
            }

            // Выделенную память тоже берём из NVML, когда он есть.
            if (nvml?.MemoryUsedBytes is { } nvmlUsed)
            {
                dedicatedUsed = nvmlUsed;
            }

            if (_dxgi.TryQueryMemory(entry.Luid, out var local, out _))
            {
                budget = local.Budget;
                reserved = local.CurrentReservation;

                // Если PDH/NVML нет, DXGI отдаёт потребление текущего процесса.
                dedicatedUsed ??= local.CurrentUsage;
            }

            ulong? primaryUsed = device.UsesSharedMemory
                ? sharedUsed ?? dedicatedUsed
                : dedicatedUsed ?? sharedUsed;

            ulong primaryTotal = device.UsesSharedMemory
                ? device.SharedMemoryBytes
                : device.DedicatedMemoryBytes;

            double? memoryUtilization = null;
            if (primaryUsed is not null && primaryTotal > 0)
            {
                memoryUtilization = Math.Clamp((double)primaryUsed.Value / primaryTotal, 0.0, 1.0);
            }

            gpus.Add(device with
            {
                MemoryUsedBytes = primaryUsed,
                DedicatedMemoryUsedBytes = dedicatedUsed,
                SharedMemoryUsedBytes = sharedUsed,
                MemoryBudgetBytes = budget,
                MemoryReservedBytes = reserved,
                MemoryUtilization = memoryUtilization,
                Utilization = BuildEngines(pdh, entry.Luid, nvml),
                Status = "ok",
            });
        }

        return new GpuSnapshot(DateTimeOffset.Now, gpus);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _nvml.Dispose();
        _pdh.Dispose();
        _dxgi.Dispose();
    }

    private static IReadOnlyDictionary<GpuEngine, double>? BuildEngines(PdhGpuSample? pdh, ulong luid, NvmlDevice? nvml)
    {
        Dictionary<GpuEngine, double>? engines = null;

        if (pdh is not null && pdh.EngineUtilization.TryGetValue(luid, out var pdhEngines))
        {
            engines = new Dictionary<GpuEngine, double>(pdhEngines);
        }

        if (nvml is not null)
        {
            engines ??= new Dictionary<GpuEngine, double>();

            if (nvml.EncoderUtilization is { } encoder)
            {
                engines[GpuEngine.Encode] = encoder;
            }

            if (nvml.DecoderUtilization is { } decoder)
            {
                engines[GpuEngine.Decode] = decoder;
            }

            if (nvml.GpuUtilization is { } general && !engines.ContainsKey(GpuEngine.General))
            {
                engines[GpuEngine.General] = general;
            }
        }

        return engines;
    }

    private static NvmlDevice? MatchNvml(
        IReadOnlyList<NvmlDevice> nvmlDevices,
        DxgiAdapter adapter,
        HashSet<string> usedNvml)
    {
        if (adapter.VendorId != NvidiaVendorId)
        {
            return null;
        }

        // Основной путь: по имени (DXGI Description и NVML Name обычно совпадают).
        foreach (var nvml in nvmlDevices)
        {
            if (!usedNvml.Contains(nvml.Id) &&
                string.Equals(nvml.Name, adapter.Name, StringComparison.OrdinalIgnoreCase))
            {
                usedNvml.Add(nvml.Id);
                return nvml;
            }
        }

        // Запасной путь: первый свободный NVIDIA-девайс.
        foreach (var nvml in nvmlDevices)
        {
            if (!usedNvml.Contains(nvml.Id))
            {
                usedNvml.Add(nvml.Id);
                return nvml;
            }
        }

        return null;
    }

    private WindowsVideoController? MatchWmi(DxgiAdapter adapter, HashSet<WindowsVideoController> used)
    {
        var adapterName = NormalizeName(adapter.Name);

        // Лучший вариант: точное совпадение по vendor+device.
        var match = _wmi.FirstOrDefault(w =>
            !used.Contains(w) && w.DriverVersion is not null &&
            w.VendorId == adapter.VendorId && w.DeviceId == adapter.DeviceId);

        // По имени: у AMD/Intel имена DXGI и WMI обычно совпадают,
        // даже если PNPDeviceID не распарсился и device id пришёл null.
        match ??= _wmi.FirstOrDefault(w =>
            !used.Contains(w) && w.DriverVersion is not null &&
            string.Equals(NormalizeName(w.Name), adapterName, StringComparison.OrdinalIgnoreCase));

        // По вендору: первый свободный контроллер того же вендора с версией.
        // Хватает для встроенной Intel UHD и одиночной AMD, а занятые записи
        // мы исключаем, так что несколько карт не перепутаются.
        match ??= _wmi.FirstOrDefault(w =>
            !used.Contains(w) && w.DriverVersion is not null && w.VendorId == adapter.VendorId);

        if (match is not null)
        {
            used.Add(match);
        }

        return match;
    }

    /// <summary>Убираем хвостовые пробелы и нулевые символы из имени DXGI</summary>
    private static string NormalizeName(string name) => name.Trim().Trim('\0').Trim();
}
