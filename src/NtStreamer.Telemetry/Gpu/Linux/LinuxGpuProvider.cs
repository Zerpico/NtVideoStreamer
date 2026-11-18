using NtStreamer.Telemetry.Gpu.Nvml;

namespace NtStreamer.Telemetry.Gpu.Linux;

/// <summary>
/// Linux-провайдер, слоистый по источникам:
/// обнаружение через /sys/bus/pci/devices (класс 0x03), NVIDIA через NVML,
/// AMD через sysfs amdgpu, остальные (Intel и пр.) через sysfs/fdinfo.
/// </summary>
internal sealed class LinuxGpuProvider : IGpuMetricsProvider
{
    public const string ProviderName = "linux-nvml-sysfs";

    private const uint NvidiaVendorId = 0x10DE;
    private const ulong SharedMemoryThreshold = 1UL << 30;

    private static readonly GpuEngine[] NvidiaEngines = { GpuEngine.General, GpuEngine.Encode, GpuEngine.Decode };

    private static readonly GpuEngine[] FdinfoEngines =
    {
        GpuEngine.General, GpuEngine.Encode, GpuEngine.Decode,
        GpuEngine.Copy, GpuEngine.Compute, GpuEngine.VideoProcessing,
    };

    // NVML пересоздаётся при повторном Discover (хэндлы протухают после обновления драйвера).
    private NvmlGpuBackend _nvml = new();
    private readonly AmdSysfsBackend _amd = new();
    private readonly FdinfoAggregator _fdinfo = new();

    private readonly Dictionary<string, LinuxDrmDevice> _devicesByBdf = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<GpuInfo> _static = new();
    private HashSet<GpuEngine> _engines = new();
    private ulong _systemRamBytes;
    private bool _disposed;

    public string Name => ProviderName;

    public IReadOnlySet<GpuEngine> SupportedEngines => _engines;

    public ValueTask DiscoverAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _devicesByBdf.Clear();
        _static.Clear();
        _systemRamBytes = LinuxSystemInfo.TotalMemoryBytes();

        foreach (var device in LinuxDeviceScanner.Scan(cancellationToken))
        {
            // Виртуальные GPU (virtio/qxl/vmwgfx/vbox/...) пропускаем
            if (LinuxPci.IsVirtual(device.VendorId, device.Driver))
            {
                continue;
            }

            // NVIDIA сам помечает GPU, которые не отдаёт через NVML (например, в MIG/vGPU).
            if (IsNvidia(device) && NvidiaProcInfo.IsExcluded(device.Bdf))
            {
                continue;
            }

            _devicesByBdf[device.Bdf] = device;
        }

        _nvml.Dispose();
        _nvml = new NvmlGpuBackend();

        // Библиотеку NVML ищем только при наличии NVIDIA-карты и проприетарного драйвера
        var nvidiaDevices = _devicesByBdf.Values.Where(d => d.VendorId == NvidiaVendorId).ToArray();
        if (nvidiaDevices.Length > 0)
        {
            var nvidiaDriverLoaded = NvidiaProcInfo.DriverVersion() is not null;
            var hasNvidiaDevice = nvidiaDevices.Any(device =>
                nvidiaDriverLoaded || device.Driver.Equals("nvidia", StringComparison.OrdinalIgnoreCase));

            if (hasNvidiaDevice)
                _nvml.TryOpen();
        }

        var engines = new HashSet<GpuEngine>();

        foreach (var device in _devicesByBdf.Values)
        {
            var gpu = BuildStatic(device);

            if (IsNvidia(device))
            {
                if (_nvml.IsAvailable && _nvml.TryGetByPciBusId(device.Bdf, out _))
                {
                    engines.UnionWith(NvidiaEngines);
                }
                else
                {
                    // Проприетарный драйвер без NVML или nouveau: движки через fdinfo.
                    engines.UnionWith(FdinfoEngines);
                }
            }
            else if (_amd.IsSupported(device.Driver))
            {
                engines.Add(GpuEngine.General);
            }
            else
            {
                engines.UnionWith(FdinfoEngines);
            }

            _static.Add(gpu);
        }

        _engines = engines;
        return ValueTask.CompletedTask;
    }

    public ValueTask<GpuSnapshot> SampleAsync(CancellationToken cancellationToken)
    {
        var fdinfo = _fdinfo.Collect(cancellationToken);
        var gpus = new List<GpuInfo>(_static.Count);

        foreach (var template in _static)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_devicesByBdf.TryGetValue(template.Id, out var device))
            {
                continue;
            }

            if (IsNvidia(device) && _nvml.IsAvailable && _nvml.TryGetByPciBusId(device.Bdf, out var nvml))
            {
                gpus.Add(BuildNvidiaMetrics(template, nvml));
                continue;
            }

            if (_amd.IsSupported(device.Driver))
            {
                gpus.Add(BuildAmdMetrics(template, _amd.Read(device)));
                continue;
            }

            gpus.Add(BuildFdinfoMetrics(
                template,
                fdinfo.Engines.TryGetValue(device.Bdf, out var engineMap) ? engineMap : null,
                fdinfo.Memory.TryGetValue(device.Bdf, out var memory) ? memory : null));
        }

        return ValueTask.FromResult(new GpuSnapshot(DateTimeOffset.Now, gpus));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _nvml.Dispose();
    }

    private GpuInfo BuildStatic(LinuxDrmDevice device)
    {
        var status = device.HasDrmNode ? "ok" : "degraded";

        if (IsNvidia(device))
        {
            if (_nvml.IsAvailable && _nvml.TryGetByPciBusId(device.Bdf, out var nvml))
            {
                return new GpuInfo
                {
                    Id = device.Bdf,
                    Name = nvml.Name ?? Describe(device),
                    Vendor = "NVIDIA",
                    DriverVersion = nvml.DriverVersion ?? NvidiaProcInfo.DriverVersion(),
                    SerialNumber = nvml.Serial,
                    DedicatedMemoryBytes = nvml.MemoryTotalBytes ?? 0,
                    SharedMemoryBytes = 0,
                    UsesSharedMemory = false,
                    IsSoftwareAdapter = false,
                    Status = status,
                };
            }

            return new GpuInfo
            {
                Id = device.Bdf,
                Name = NvidiaProcInfo.Model(device.Bdf) ?? Describe(device),
                Vendor = "NVIDIA",
                DriverVersion = NvidiaProcInfo.DriverVersion() ?? LinuxPci.DescribeDriver(device.Driver),
                SerialNumber = null,
                DedicatedMemoryBytes = 0,
                SharedMemoryBytes = 0,
                UsesSharedMemory = false,
                IsSoftwareAdapter = false,
                Status = status,
            };
        }

        if (_amd.IsSupported(device.Driver))
        {
            var state = _amd.Read(device);
            var dedicated = state.VramTotal ?? 0;
            var shared = state.GttTotal ?? 0;
            var usesShared = dedicated == 0 || (dedicated < SharedMemoryThreshold && shared > dedicated);

            return new GpuInfo
            {
                Id = device.Bdf,
                Name = Describe(device),
                Vendor = GpuVendors.Name(device.VendorId),
                DriverVersion = LinuxPci.DescribeDriver(device.Driver),
                SerialNumber = null,
                DedicatedMemoryBytes = dedicated,
                SharedMemoryBytes = shared,
                UsesSharedMemory = usesShared,
                IsSoftwareAdapter = false,
                Status = status,
            };
        }

        // Intel и прочие: локальная память (Arc) идёт как dedicated, иначе системная RAM как shared.
        var localMemory = IntelLocalMemory.Read(device.CardName);
        var usesSharedMemory = localMemory == 0;

        return new GpuInfo
        {
            Id = device.Bdf,
            Name = Describe(device),
            Vendor = GpuVendors.Name(device.VendorId),
            DriverVersion = LinuxPci.DescribeDriver(device.Driver),
            SerialNumber = null,
            DedicatedMemoryBytes = localMemory,
            SharedMemoryBytes = usesSharedMemory ? _systemRamBytes : 0,
            UsesSharedMemory = usesSharedMemory,
            IsSoftwareAdapter = false,
            Status = status,
        };
    }

    private static GpuInfo BuildNvidiaMetrics(GpuInfo template, NvmlDevice nvml)
    {
        var used = nvml.MemoryUsedBytes;
        double? memoryUtilization = used is not null && template.DedicatedMemoryBytes > 0
            ? Math.Clamp((double)used.Value / template.DedicatedMemoryBytes, 0.0, 1.0)
            : null;

        var engines = new Dictionary<GpuEngine, double>();
        if (nvml.GpuUtilization is { } general)
        {
            engines[GpuEngine.General] = general;
        }

        if (nvml.EncoderUtilization is { } encoder)
        {
            engines[GpuEngine.Encode] = encoder;
        }

        if (nvml.DecoderUtilization is { } decoder)
        {
            engines[GpuEngine.Decode] = decoder;
        }

        return template with
        {
            MemoryUsedBytes = used,
            DedicatedMemoryUsedBytes = used,
            MemoryUtilization = memoryUtilization,
            Utilization = engines.Count > 0 ? engines : null,
            Status = template.Status,
        };
    }

    private static GpuInfo BuildAmdMetrics(GpuInfo template, AmdGpuState state)
    {
        ulong? primaryUsed = template.UsesSharedMemory
            ? state.GttUsed ?? state.VramUsed
            : state.VramUsed ?? state.GttUsed;

        ulong primaryTotal = template.UsesSharedMemory ? template.SharedMemoryBytes : template.DedicatedMemoryBytes;

        double? memoryUtilization = primaryUsed is not null && primaryTotal > 0
            ? Math.Clamp((double)primaryUsed.Value / primaryTotal, 0.0, 1.0)
            : null;

        IReadOnlyDictionary<GpuEngine, double>? engines = null;
        if (state.BusyPercent is { } busy)
        {
            engines = new Dictionary<GpuEngine, double>
            {
                [GpuEngine.General] = Math.Clamp(busy / 100.0, 0.0, 1.0),
            };
        }

        return template with
        {
            MemoryUsedBytes = primaryUsed,
            DedicatedMemoryUsedBytes = state.VramUsed,
            SharedMemoryUsedBytes = state.GttUsed,
            MemoryUtilization = memoryUtilization,
            Utilization = engines,
            Status = template.Status,
        };
    }

    private static GpuInfo BuildFdinfoMetrics(
        GpuInfo template,
        IReadOnlyDictionary<GpuEngine, double>? engines,
        (ulong Dedicated, ulong Shared)? memory)
    {
        ulong? dedicatedUsed = memory?.Dedicated;
        ulong? sharedUsed = memory?.Shared;

        ulong? primaryUsed = template.UsesSharedMemory
            ? sharedUsed ?? dedicatedUsed
            : dedicatedUsed ?? sharedUsed;

        ulong primaryTotal = template.UsesSharedMemory ? template.SharedMemoryBytes : template.DedicatedMemoryBytes;

        double? memoryUtilization = primaryUsed is not null && primaryTotal > 0
            ? Math.Clamp((double)primaryUsed.Value / primaryTotal, 0.0, 1.0)
            : null;

        return template with
        {
            MemoryUsedBytes = primaryUsed,
            DedicatedMemoryUsedBytes = dedicatedUsed,
            SharedMemoryUsedBytes = sharedUsed,
            MemoryUtilization = memoryUtilization,
            Utilization = engines,
            Status = template.Status,
        };
    }

    private static bool IsNvidia(LinuxDrmDevice device) =>
        device.VendorId == NvidiaVendorId ||
        device.Driver.Equals("nvidia", StringComparison.OrdinalIgnoreCase) ||
        device.Driver.Equals("nouveau", StringComparison.OrdinalIgnoreCase);

    private static string Describe(LinuxDrmDevice device)
    {
        var vendor = GpuVendors.Name(device.VendorId);
        var name = PciIdsDatabase.Lookup(device.VendorId, device.DeviceId);
        if (string.IsNullOrEmpty(name))
        {
            return $"{vendor} GPU {device.DeviceId:X4}";
        }

        return name.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? name : $"{vendor} {name}";
    }
}
