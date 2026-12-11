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

    // Устройства с открытой сессией -> метка открытия: повторное закрытие старой сессии не освободит новую.
    // Снимок держит только замок устройства.
    private readonly ConcurrentDictionary<string, object> _busy = new(StringComparer.OrdinalIgnoreCase);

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

            // Второе открытие рвёт поток сессии; пока устройство открыто, режимы не меняются.
            if (IsBusy(device.Id))
            {
                return _details.TryGetValue(device.Id, out var entry) ? entry.Details : throw CaptureDeviceBusyException.InUse(device.Name);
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

        // До координатора: иначе отказ запишется как неудачный захват и следующий запрос получит 429.
        if (IsBusy(device.Id))
        {
            throw CaptureDeviceBusyException.InUse(device.Name);
        }

        return await _snapshots.GetAsync(device, mode, cancellationToken);
    }

    public bool IsBusy(string id) => _busy.ContainsKey(id);

    public async Task<IVideoCaptureSession?> OpenVideoAsync(string id, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        var (device, backend) = await FindAsync(id, CaptureDeviceType.Video, cancellationToken);
        if (device is null)
        {
            return null;
        }

        if (backend is not IVideoCaptureBackend video) return null;
        return await OpenAsync(device, video, async release => new VideoSessionLease(
            await video.OpenVideoAsync(device, mode, VideoCapturePurpose.Stream, cancellationToken), release), cancellationToken);
    }

    public async Task<IAudioCaptureSession?> OpenAudioAsync(string id, AudioCapability mode, CancellationToken cancellationToken)
    {
        var (device, backend) = await FindAsync(id, CaptureDeviceType.Audio, cancellationToken);
        if (device is null)
        {
            return null;
        }

        if (backend is not IAudioCaptureBackend audio) return null;
        return await OpenAsync(device, audio, async release => new AudioSessionLease(
            await audio.OpenAudioAsync(device, mode, cancellationToken), release), cancellationToken);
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
    // Устройство занято до закрытия сессии: open получает колбэк, который сессия вызывает в Dispose.
    // Режимы читаются заранее: пока устройство открыто, GetDetailsAsync отдаёт только их.
    private async Task<T> OpenAsync<T>(CaptureDeviceInfo device, ICaptureDeviceBackend backend, Func<Action, Task<T>> open,
        CancellationToken cancellationToken)
    {
        var gate = _deviceLocks.GetOrAdd(device.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var opening = new object();
            if (!_busy.TryAdd(device.Id, opening))
            {
                throw CaptureDeviceBusyException.InUse(device.Name);
            }

            void Release() => _busy.TryRemove(KeyValuePair.Create(device.Id, opening));

            try
            {
                if (!_details.ContainsKey(device.Id))
                {
                    _details[device.Id] = (await backend.GetDetailsAsync(device, cancellationToken), _time.GetTimestamp());
                }

                return await open(Release);
            }
            catch
            {
                Release();
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<DeviceSnapshot> CaptureJpegAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        var backend = _backends.OfType<IVideoCaptureBackend>().First(b => b.Backend == device.Backend);

        // Замок устройства и есть резерв снимка: сессия ждёт его же, чтобы открыться.
        var gate = _deviceLocks.GetOrAdd(device.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        CapturedFrame frame;
        try
        {
            if (IsBusy(device.Id))
            {
                throw CaptureDeviceBusyException.InUse(device.Name);
            }

            using var session = await backend.OpenVideoAsync(device, mode, VideoCapturePurpose.Snapshot, cancellationToken);
            frame = await Task.Run(() =>
            {
                // Первые кадры после открытия могут быть тёмными, пока настраивается экспозиция.
                int received = 0;
                try
                {
                    for (; received < 5; received++) session.Read(cancellationToken);
                    return session.Read(cancellationToken);
                }
                catch (CaptureStreamException ex)
                {
                    throw new CaptureStreamException($"Snapshot {device.Name}: {session.Width}x{session.Height} {session.Format}, " +
                        $"{received} frames received: {ex.Message}", ex);
                }
            }, cancellationToken);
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
