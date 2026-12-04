using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Устройства всех бэкендов платформы. Перечисление дешёвое, но не бесплатное, а чтение режимов
/// открывает устройство (сотни миллисекунд), поэтому оба результата кэшируются.
/// </summary>
internal sealed class CaptureDeviceService : ICaptureDeviceService, IDisposable
{
    private static readonly TimeSpan ListTtl = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DetailsTtl = TimeSpan.FromSeconds(30);

    private readonly IReadOnlyList<ICaptureDeviceBackend> _backends;
    private readonly IJpegFrameEncoder _jpegEncoder;
    private readonly ILogger<CaptureDeviceService> _logger;
    private readonly TimeProvider _time;
    private readonly SnapshotCoordinator _snapshots;

    private readonly SemaphoreSlim _listLock = new(1, 1);
    private DeviceListSnapshot? _devices;

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _deviceLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (CaptureDeviceDetails Details, long Stamp)> _details =
        new(StringComparer.Ordinal);

    public CaptureDeviceService(
        IEnumerable<ICaptureDeviceBackend> backends,
        IJpegFrameEncoder jpegEncoder,
        ILogger<CaptureDeviceService> logger,
        TimeProvider? time = null,
        SnapshotLimits? snapshotLimits = null)
    {
        _backends = backends.ToList();
        _jpegEncoder = jpegEncoder;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _snapshots = new SnapshotCoordinator(CaptureJpegAsync, snapshotLimits ?? new SnapshotLimits(), _time);
    }

    public async Task<IReadOnlyList<CaptureDeviceInfo>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        if (_devices is { } fresh && IsFresh(fresh.Stamp, ListTtl))
        {
            return fresh.Devices;
        }

        await _listLock.WaitAsync(cancellationToken);
        try
        {
            if (_devices is { } refreshed && IsFresh(refreshed.Stamp, ListTtl))
            {
                return refreshed.Devices;
            }

            var all = new List<CaptureDeviceInfo>();
            foreach (var backend in _backends)
            {
                try
                {
                    all.AddRange(await backend.EnumerateAsync(cancellationToken));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Один сломанный бэкенд не должен прятать устройства остальных.
                    _logger.LogWarning(ex, "Capture device enumeration failed in backend {Backend}", backend.Backend);
                }
            }

            var devices = all
                .DistinctBy(d => d.Id, StringComparer.Ordinal)
                .OrderBy(d => d.Type)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _devices = new DeviceListSnapshot(devices, _time.GetTimestamp());
            return devices;
        }
        finally
        {
            _listLock.Release();
        }
    }

    public async Task<CaptureDeviceDetails?> GetDetailsAsync(string id, CancellationToken cancellationToken)
    {
        var devices = await GetDevicesAsync(cancellationToken);
        var device = devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        if (device is null)
        {
            return null;
        }

        if (TryGetCachedDetails(device.Id, out var cached))
        {
            return cached;
        }

        var backend = _backends.FirstOrDefault(b => b.Backend == device.Backend);
        if (backend is null)
        {
            return null;
        }

        // Одновременное открытие одного устройства из двух запросов второй получит как «занято».
        var gate = _deviceLocks.GetOrAdd(device.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCachedDetails(device.Id, out cached))
            {
                return cached;
            }

            var details = await backend.GetDetailsAsync(device, cancellationToken);
            _details[device.Id] = (details, _time.GetTimestamp());
            return details;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<DeviceSnapshot?> GetSnapshotAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        var devices = await GetDevicesAsync(cancellationToken);
        var device = devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        if (device is null || !_backends.Any(b => b.Backend == device.Backend))
        {
            return null;
        }

        if (device.Type != CaptureDeviceType.Video)
        {
            throw new CaptureModeNotSupportedException($"Снимок доступен только для видеоустройств, '{device.Name}' - аудио.");
        }

        return await _snapshots.GetAsync(device, mode, cancellationToken);
    }

    private async Task<DeviceSnapshot> CaptureJpegAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        var backend = _backends.First(b => b.Backend == device.Backend);

        // Тот же замок, что и у чтения режимов: два открытия одного устройства подряд второе получит как «занято».
        var gate = _deviceLocks.GetOrAdd(device.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        CapturedFrame frame;
        try
        {
            frame = await backend.CaptureFrameAsync(device, mode, cancellationToken);
        }
        finally
        {
            gate.Release();
        }

        // Кодирование уже без замка: устройство закрыто, сырой кадр живёт только до конца этого метода.
        var jpeg = _jpegEncoder.Encode(frame);
        return new DeviceSnapshot(jpeg, frame.Width, frame.Height, TimeSpan.Zero);
    }

    private bool TryGetCachedDetails(string id, out CaptureDeviceDetails? details)
    {
        if (_details.TryGetValue(id, out var entry) && IsFresh(entry.Stamp, DetailsTtl))
        {
            details = entry.Details;
            return true;
        }

        details = null;
        return false;
    }

    private bool IsFresh(long stamp, TimeSpan ttl) => _time.GetElapsedTime(stamp) < ttl;

    private sealed record DeviceListSnapshot(IReadOnlyList<CaptureDeviceInfo> Devices, long Stamp);

    public void Dispose()
    {
        _snapshots.Dispose();
        _listLock.Dispose();
        foreach (var gate in _deviceLocks.Values)
        {
            gate.Dispose();
        }
    }
}
