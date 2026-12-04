using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Ограничивает, как часто снимки открывают устройства, чтобы поток запросов (или DDoS) не превратился
/// в поток открытий камеры:
/// <list type="bullet">
/// <item>на устройство - один захват за раз; запросы с тем же режимом ждут его результат;</item>
/// <item>готовый JPEG живёт <see cref="SnapshotLimits.CacheTtl"/> и отдаётся без захвата;</item>
/// <item>между открытиями одного устройства - не меньше <see cref="SnapshotLimits.MinInterval"/>;</item>
/// <item>одновременно захватываются не больше <see cref="SnapshotLimits.MaxConcurrentCaptures"/> устройств;</item>
/// <item>«устройство занято» запоминается на <see cref="SnapshotLimits.BusyTtl"/>.</item>
/// </list>
/// Всё, что не укладывается в лимиты, сразу получает <see cref="CaptureThrottledException"/> - очереди нет.
/// Хранится только последний JPEG устройства, сырой кадр живёт лишь на время кодирования.
/// </summary>
internal sealed class SnapshotCoordinator : IDisposable
{
    public delegate Task<DeviceSnapshot> CaptureFunc(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken);

    private readonly CaptureFunc _capture;
    private readonly SnapshotLimits _limits;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _shutdown = new();

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DeviceState> _devices = new(StringComparer.Ordinal);
    private int _activeCaptures;

    public SnapshotCoordinator(CaptureFunc capture, SnapshotLimits limits, TimeProvider time)
    {
        _capture = capture;
        _limits = limits;
        _time = time;
    }

    public async Task<DeviceSnapshot> GetAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeviceState state;
        Task<DeviceSnapshot> pending;
        TaskCompletionSource<DeviceSnapshot>? completion = null;

        lock (_lock)
        {
            long now = _time.GetTimestamp();

            if (!_devices.TryGetValue(device.Id, out state!))
            {
                state = new DeviceState();
                _devices[device.Id] = state;
            }

            if (state.Snapshot is { } snapshot && state.CachedMode == mode
                && Elapsed(state.CachedAt, now) < _limits.CacheTtl)
            {
                return snapshot with { Age = Elapsed(state.CachedAt, now) };
            }

            if (state.InFlight is { } inFlight)
            {
                if (state.ActiveMode != mode)
                {
                    throw Throttled(device, _limits.MinInterval);
                }

                pending = inFlight;
            }
            else
            {
                CheckCaptureAllowed(device, state, now);
                completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = completion.Task;
                _activeCaptures++;
                state.LastStart = now;
                state.Busy = null;
                state.ActiveMode = mode;
                state.InFlight = pending;
            }
        }

        // Состояние уже зарегистрировано: другие запросы могут присоединиться даже к мгновенному захвату.
        if (completion is not null)
        {
            _ = CaptureAndCompleteAsync(device, mode, state, completion);
        }

        // Отмена клиента отменяет только его ожидание: захват нужен остальным, кто ждёт тот же режим.
        return await pending.WaitAsync(cancellationToken);
    }

    // Вызывается под _lock, до регистрации нового захвата.
    private void CheckCaptureAllowed(CaptureDeviceInfo device, DeviceState state, long now)
    {
        if (state.Busy is { } busy && Elapsed(busy.Stamp, now) < _limits.BusyTtl)
        {
            throw new CaptureDeviceBusyException(busy.Error.Message, busy.Error);
        }

        if (state.LastStart is { } lastStart && Elapsed(lastStart, now) < _limits.MinInterval)
        {
            throw Throttled(device, _limits.MinInterval - Elapsed(lastStart, now));
        }

        if (_activeCaptures >= _limits.MaxConcurrentCaptures)
        {
            throw Throttled(device, _limits.MinInterval);
        }
    }

    // Один захват обслуживает всех ожидающих; результат или ошибка передаются через completion.
    private async Task CaptureAndCompleteAsync(CaptureDeviceInfo device, VideoModeRequest mode,
        DeviceState state, TaskCompletionSource<DeviceSnapshot> completion)
    {
        DeviceSnapshot? snapshot = null;
        Exception? error = null;
        try
        {
            snapshot = await CaptureWithTimeoutAsync(device, mode);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        lock (_lock)
        {
            _activeCaptures--;
            state.InFlight = null;
            state.ActiveMode = null;

            if (snapshot is not null)
            {
                state.Snapshot = snapshot;
                state.CachedMode = mode;
                state.CachedAt = _time.GetTimestamp();
                completion.SetResult(snapshot);
            }
            else
            {
                if (error is CaptureDeviceBusyException busy)
                {
                    state.Busy = (busy, _time.GetTimestamp());
                }

                if (error is OperationCanceledException cancelled)
                {
                    completion.SetCanceled(cancelled.CancellationToken);
                }
                else
                {
                    completion.SetException(error!);
                    // Ошибка учтена и тогда, когда все клиенты уже отменили ожидание.
                    _ = completion.Task.Exception;
                }
            }
        }
    }

    private async Task<DeviceSnapshot> CaptureWithTimeoutAsync(CaptureDeviceInfo device, VideoModeRequest mode)
    {
        using var timeout = new CancellationTokenSource(_limits.CaptureTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, _shutdown.Token);
        try
        {
            return await _capture(device, mode, linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !_shutdown.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Устройство '{device.Name}' не отдало кадр за {_limits.CaptureTimeout.TotalSeconds:0.#} с.");
        }
    }

    private TimeSpan Elapsed(long from, long to) => _time.GetElapsedTime(from, to);

    private static CaptureThrottledException Throttled(CaptureDeviceInfo device, TimeSpan retryAfter) =>
        new($"Снимки с устройства '{device.Name}' запрашиваются слишком часто.", retryAfter);

    public void Dispose()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
    }

    private sealed class DeviceState
    {
        public Task<DeviceSnapshot>? InFlight;
        public VideoModeRequest? ActiveMode;

        /// <summary> Последний снимок; просроченный не удаляется, а заменяется следующим </summary>
        public DeviceSnapshot? Snapshot;
        public VideoModeRequest? CachedMode;
        public long CachedAt;
        public long? LastStart;
        public (CaptureDeviceBusyException Error, long Stamp)? Busy;
    }
}

/// <summary>
/// Лимиты снимков. Значения по умолчанию - разумные для USB-камер; в тестах подменяются.
/// </summary>
internal sealed record SnapshotLimits
{
    public TimeSpan CacheTtl { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan BusyTtl { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan CaptureTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public int MaxConcurrentCaptures { get; init; } = 2;
}
