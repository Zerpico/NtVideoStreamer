using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices;

/// <summary>
/// Ограничивает, как часто снимки открывают устройства, чтобы поток запросов (или DDoS) не превратился
/// в поток открытий камеры:
/// <list type="bullet">
/// <item>на устройство - один захват за раз; запросы с тем же режимом ждут его результат;</item>
/// <item>готовый JPEG живёт <see cref="SnapshotLimits.CacheTtl"/> и отдаётся без захвата;</item>
/// <item>после захвата, удачного или нет, устройство не открывается <see cref="SnapshotLimits.MinInterval"/>.</item>
/// </list>
/// Всё, что не укладывается в лимиты, сразу получает <see cref="CaptureThrottledException"/> - очереди нет.
/// Хранится только последний JPEG устройства, сырой кадр живёт лишь на время кодирования.
/// </summary>
internal sealed class SnapshotCoordinator : IAsyncDisposable
{
    public delegate Task<DeviceSnapshot> CaptureFunc(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken);

    private readonly CaptureFunc _capture;
    private readonly SnapshotLimits _limits;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _shutdown = new();

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DeviceState> _devices = new(StringComparer.Ordinal);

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
            ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);

            if (!_devices.TryGetValue(device.Id, out state!))
            {
                state = new DeviceState();
                _devices[device.Id] = state;
            }

            if (state.InFlight is { } inFlight)
            {
                if (state.Mode != mode)
                {
                    throw Throttled(device, _limits.MinInterval);
                }

                pending = inFlight;
            }
            else
            {
                if (state.FinishedAt is { } finishedAt)
                {
                    var age = _time.GetElapsedTime(finishedAt);
                    if (state.Snapshot is { } snapshot && state.Mode == mode && age < _limits.CacheTtl)
                    {
                        return snapshot with { Age = age };
                    }

                    if (age < _limits.MinInterval)
                    {
                        throw Throttled(device, _limits.MinInterval - age);
                    }
                }

                completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = completion.Task;
                state.Mode = mode;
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

    // Один захват обслуживает всех ожидающих; результат или ошибка передаются через completion.
    private async Task CaptureAndCompleteAsync(CaptureDeviceInfo device, VideoModeRequest mode,
        DeviceState state, TaskCompletionSource<DeviceSnapshot> completion)
    {
        try
        {
            var snapshot = await CaptureWithTimeoutAsync(device, mode);
            Finish(state, snapshot);
            completion.SetResult(snapshot);
        }
        catch (Exception ex)
        {
            Finish(state, null);
            completion.SetException(ex);
            // Ошибка учтена и тогда, когда все клиенты уже отменили ожидание.
            _ = completion.Task.Exception;
        }
    }

    private void Finish(DeviceState state, DeviceSnapshot? snapshot)
    {
        lock (_lock)
        {
            state.InFlight = null;
            state.Snapshot = snapshot;
            state.FinishedAt = _time.GetTimestamp();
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

    private static CaptureThrottledException Throttled(CaptureDeviceInfo device, TimeSpan retryAfter) =>
        new($"Снимки с устройства '{device.Name}' запрашиваются слишком часто.", retryAfter);

    /// <summary>
    /// Отменяет захваты и ждёт, пока они отпустят устройства: захват может пережить запрос, который его начал.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Task cancellation;
        Task[] pending;
        lock (_lock)
        {
            if (_shutdown.IsCancellationRequested)
            {
                return;
            }

            // Токен отменяется сразу, а колбэки отмены выполняются уже вне замка.
            cancellation = _shutdown.CancelAsync();
            pending = [.. _devices.Values.Select(s => s.InFlight).OfType<Task>()];
        }

        await Task.WhenAll([cancellation, .. pending]).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _shutdown.Dispose();
    }

    private sealed class DeviceState
    {
        /// <summary> Режим текущего или последнего захвата </summary>
        public VideoModeRequest? Mode;
        public Task<DeviceSnapshot>? InFlight;

        /// <summary> Результат последнего захвата; просроченный не удаляется, а заменяется следующим </summary>
        public DeviceSnapshot? Snapshot;
        public long? FinishedAt;
    }
}

/// <summary>
/// Лимиты снимков. Значения по умолчанию - разумные для USB-камер; в тестах подменяются.
/// </summary>
internal sealed record SnapshotLimits
{
    public TimeSpan CacheTtl { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan CaptureTimeout { get; init; } = TimeSpan.FromSeconds(5);
}
