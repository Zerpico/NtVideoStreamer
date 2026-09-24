using System.Runtime.InteropServices;

namespace NtStreamer.Telemetry.Gpu.Nvml;

/// <summary>Снимок одного устройства NVIDIA из NVML.</summary>
internal sealed record NvmlDevice(
    string Id,
    string? PciBusId,
    string? Name,
    string? Serial,
    string? DriverVersion,
    ulong? MemoryTotalBytes,
    ulong? MemoryUsedBytes,
    double? GpuUtilization,
    double? EncoderUtilization,
    double? DecoderUtilization);

/// <summary>
/// Кроссплатформенный бэкенд NVML. Работает и на Windows, и на Linux.
/// Если библиотека недоступна (нет драйвера, nouveau, старая карта), IsAvailable == false
/// и весь бэкенд просто игнорируется.
/// </summary>
internal sealed class NvmlGpuBackend : IDisposable
{
    private const int StringCapacity = 96;

    private NvmlInterop.NvmlInit? _init;
    private NvmlInterop.NvmlShutdown? _shutdown;
    private NvmlInterop.NvmlDeviceGetCount? _getCount;
    private NvmlInterop.NvmlDeviceGetHandleByIndex? _getHandleByIndex;
    private NvmlInterop.NvmlDeviceGetHandleByPciBusId? _getHandleByPciBusId;
    private NvmlInterop.NvmlDeviceGetString? _getName;
    private NvmlInterop.NvmlDeviceGetString? _getSerial;
    private NvmlInterop.NvmlDeviceGetMemoryInfo? _getMemory;
    private NvmlInterop.NvmlDeviceGetUtilizationRates? _getUtilization;
    private NvmlInterop.NvmlDeviceGetEncoderUtilization? _getEncoderUtilization;
    private NvmlInterop.NvmlDeviceGetDecoderUtilization? _getDecoderUtilization;
    private NvmlInterop.NvmlSystemGetString? _getDriverVersion;

    private string? _driverVersion;

    public bool IsAvailable { get; private set; }

    public string? LibraryPath => NvmlLibrary.LoadedPath;

    public string? DriverVersion => _driverVersion;

    public bool TryOpen()
    {
        if (IsAvailable)
        {
            return true;
        }

        if (!NvmlLibrary.TryResolve())
        {
            return false;
        }

        _init = NvmlLibrary.GetExport<NvmlInterop.NvmlInit>("nvmlInit_v2")
                ?? NvmlLibrary.GetExport<NvmlInterop.NvmlInit>("nvmlInit");
        _shutdown = NvmlLibrary.GetExport<NvmlInterop.NvmlShutdown>("nvmlShutdown");
        _getCount = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetCount>("nvmlDeviceGetCount_v2")
                    ?? NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetCount>("nvmlDeviceGetCount");
        _getHandleByIndex = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetHandleByIndex>("nvmlDeviceGetHandleByIndex_v2")
                            ?? NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetHandleByIndex>("nvmlDeviceGetHandleByIndex");
        _getHandleByPciBusId = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetHandleByPciBusId>("nvmlDeviceGetHandleByPciBusId_v2")
                               ?? NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetHandleByPciBusId>("nvmlDeviceGetHandleByPciBusId");
        _getName = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetString>("nvmlDeviceGetName");
        _getSerial = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetString>("nvmlDeviceGetSerial");
        _getMemory = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetMemoryInfo>("nvmlDeviceGetMemoryInfo");
        _getUtilization = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetUtilizationRates>("nvmlDeviceGetUtilizationRates");
        _getEncoderUtilization = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetEncoderUtilization>("nvmlDeviceGetEncoderUtilization");
        _getDecoderUtilization = NvmlLibrary.GetExport<NvmlInterop.NvmlDeviceGetDecoderUtilization>("nvmlDeviceGetDecoderUtilization");
        _getDriverVersion = NvmlLibrary.GetExport<NvmlInterop.NvmlSystemGetString>("nvmlSystemGetDriverVersion");

        if (_init is null || _getCount is null || _getHandleByIndex is null)
        {
            return false;
        }

        if (_init() != NvmlReturn.Success)
        {
            return false;
        }

        _driverVersion = _getDriverVersion is null ? null : InvokeSystemString(_getDriverVersion);
        IsAvailable = true;
        return true;
    }

    /// <summary>Все устройства NVIDIA (по индексу NVML). На Linux используется как фолбэк.</summary>
    public IReadOnlyList<NvmlDevice> QueryAll(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable || _getCount is null || _getHandleByIndex is null)
        {
            return Array.Empty<NvmlDevice>();
        }

        if (_getCount(out var count) != NvmlReturn.Success)
        {
            return Array.Empty<NvmlDevice>();
        }

        var devices = new List<NvmlDevice>((int)count);
        for (uint index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_getHandleByIndex(index, out var handle) != NvmlReturn.Success)
            {
                continue;
            }

            devices.Add(ReadDevice(handle, $"nvml:{index}", null));
        }

        return devices;
    }

    /// <summary>Найти устройство по PCI-адресу (BDF вида "0000:01:00.0").</summary>
    public bool TryGetByPciBusId(string pciBusId, out NvmlDevice device)
    {
        device = null!;
        if (!IsAvailable || _getHandleByPciBusId is null)
        {
            return false;
        }

        foreach (var candidate in BusIdVariants(pciBusId))
        {
            if (_getHandleByPciBusId(candidate, out var handle) == NvmlReturn.Success)
            {
                device = ReadDevice(handle, $"pci:{pciBusId}", pciBusId);
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (IsAvailable)
        {
            _shutdown?.Invoke();
        }

        IsAvailable = false;
        _driverVersion = null;
    }

    private NvmlDevice ReadDevice(IntPtr handle, string id, string? pciBusId)
    {
        var name = _getName is null ? null : InvokeDeviceString(_getName, handle);
        var serial = _getSerial is null ? null : InvokeDeviceString(_getSerial, handle);

        ulong? total = null;
        ulong? used = null;
        if (_getMemory is not null && _getMemory(handle, out var memory) == NvmlReturn.Success)
        {
            total = memory.Total;
            used = memory.Used;
        }

        double? gpu = null;
        if (_getUtilization is not null && _getUtilization(handle, out var utilization) == NvmlReturn.Success)
        {
            gpu = utilization.Gpu / 100.0;
        }

        double? encoder = null;
        if (_getEncoderUtilization is not null &&
            _getEncoderUtilization(handle, out var encoderUtil, out _) == NvmlReturn.Success)
        {
            encoder = encoderUtil / 100.0;
        }

        double? decoder = null;
        if (_getDecoderUtilization is not null &&
            _getDecoderUtilization(handle, out var decoderUtil, out _) == NvmlReturn.Success)
        {
            decoder = decoderUtil / 100.0;
        }

        return new NvmlDevice(
            id, pciBusId, name, serial, _driverVersion, total, used, gpu, encoder, decoder);
    }

    private static string? InvokeDeviceString(NvmlInterop.NvmlDeviceGetString function, IntPtr device)
    {
        var buffer = Marshal.AllocHGlobal(StringCapacity);
        try
        {
            if (function(device, buffer, StringCapacity) != NvmlReturn.Success)
            {
                return null;
            }

            var value = Marshal.PtrToStringAnsi(buffer);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string? InvokeSystemString(NvmlInterop.NvmlSystemGetString function)
    {
        var buffer = Marshal.AllocHGlobal(StringCapacity);
        try
        {
            if (function(buffer, StringCapacity) != NvmlReturn.Success)
            {
                return null;
            }

            var value = Marshal.PtrToStringAnsi(buffer);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static IEnumerable<string> BusIdVariants(string pciBusId)
    {
        yield return pciBusId;

        // NVML иногда ожидает 8-значный domain: 00000000:01:00.0
        var parts = pciBusId.Split(':');
        if (parts.Length == 3 && parts[0].Length == 4)
        {
            yield return $"00000000:{parts[1]}:{parts[2]}";
        }
    }
}
