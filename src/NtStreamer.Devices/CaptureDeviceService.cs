using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Устройства всех бэкендов платформы. Перечисление дешёвое, но не бесплатное, а чтение режимов
/// открывает устройство (сотни миллисекунд), поэтому оба результата кэшируются.
/// </summary>
internal sealed class CaptureDeviceService : ICaptureDeviceService, IAsyncDisposable
{
    private static readonly TimeSpan ListTtl = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DetailsTtl = TimeSpan.FromSeconds(30);

    private readonly IReadOnlyList<ICaptureDeviceBackend> _backends;
    private readonly IJpegFrameEncoder _jpegEncoder;
    private readonly ILogger<CaptureDeviceService> _logger;
    private readonly TimeProvider _time;
    private readonly SnapshotCoordinator _snapshots;

    // Используем только WaitAsync: системные wait handles не создаются.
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

    public async Task<IVideoCaptureSession?> OpenVideoAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        var (device, backend) = await FindAsync(id, CaptureDeviceType.Video, cancellationToken);
        return device is null ? null : await OpenAsync(device, () => backend!.OpenVideoAsync(device, mode, cancellationToken), cancellationToken);
    }

    public async Task<IAudioCaptureSession?> OpenAudioAsync(string id, AudioCapability mode, CancellationToken cancellationToken)
    {
        var (device, backend) = await FindAsync(id, CaptureDeviceType.Audio, cancellationToken);
        return device is null ? null : await OpenAsync(device, () => backend!.OpenAudioAsync(device, mode, cancellationToken), cancellationToken);
    }

    private async Task<(CaptureDeviceInfo? Device, ICaptureDeviceBackend? Backend)> FindAsync(
        string id, CaptureDeviceType type, CancellationToken cancellationToken)
    {
        var devices = await GetDevicesAsync(cancellationToken);
        var device = devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        var backend = device is null ? null : _backends.FirstOrDefault(b => b.Backend == device.Backend);
        if (device is null || backend is null)
        {
            return (null, null);
        }

        if (device.Type != type)
        {
            throw new CaptureModeNotSupportedException($"Устройство '{device.Name}' - не {(type == CaptureDeviceType.Video ? "камера" : "микрофон")}.");
        }

        return (device, backend);
    }

    // Открытие - под замком устройства, как снимок и чтение режимов; чтение кадров - уже без него.
    private async Task<T> OpenAsync<T>(CaptureDeviceInfo device, Func<Task<T>> open, CancellationToken cancellationToken)
    {
        var gate = _deviceLocks.GetOrAdd(device.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await open();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<DeviceSnapshot> CaptureJpegAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        var backend = _backends.First(b => b.Backend == device.Backend);

        // Снимок и чтение режимов не открывают устройство одновременно.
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

    // HTTP-запросы завершает хост; общий захват может пережить свой запрос.
    public ValueTask DisposeAsync() => _snapshots.DisposeAsync();
}
