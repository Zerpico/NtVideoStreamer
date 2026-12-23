using System.Net;

namespace NtStreamer.Client.Shared.Servers;

public enum ServerAvailabilityState
{
    Unknown,
    Online,
    Unavailable,
}

/// <summary>
/// Доступность одного сервера. Реальные HTTP-запросы сразу сообщают об успешном ответе,
/// а транспортные ошибки запускают лёгкую проверку. Проверка периодически выполняется,
/// пока приложение видно пользователю, и автоматически находит восстановление связи.
/// </summary>
public sealed class ServerAvailability : IDisposable
{
    internal static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(4);
    internal static readonly TimeSpan OnlineCheckInterval = TimeSpan.FromSeconds(25);
    internal static readonly TimeSpan InitialUnavailableCheckInterval = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan MaxUnavailableCheckInterval = TimeSpan.FromSeconds(30);

    private readonly object _sync = new();
    private readonly Func<CancellationToken, Task<bool>> _probe;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _lifetime = new();

    private HttpClient _probeHttp;
    private CancellationTokenSource _probeCancellation;
    private CancellationTokenSource? _delayCancellation;
    private Task? _loopTask;
    private Task? _probeTask;
    private bool _probeAgain;
    private bool _isChecking;
    private bool _paused;
    private bool _disposed;
    private bool _recoveryPending;
    private long _recoveryCount;
    private int _evidenceVersion;
    private ServerAvailabilityState _state = ServerAvailabilityState.Unknown;
    private DateTimeOffset? _lastChecked;
    private DateTimeOffset? _lastSuccess;
    private DateTimeOffset _nextProbeAt = DateTimeOffset.MinValue;
    private TimeSpan _unavailableInterval = InitialUnavailableCheckInterval;

    public ServerAvailability(Uri baseAddress)
        : this(baseAddress, probe: null, startLoop: true, timeProvider: null)
    {
    }

    internal ServerAvailability(
        Uri baseAddress,
        Func<CancellationToken, Task<bool>>? probe,
        bool startLoop,
        TimeProvider? timeProvider)
    {
        _probe = probe ?? ProbeAsync;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _probeHttp = CreateProbeClient(baseAddress);
        _probeCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);

        if (startLoop)
            _loopTask = Task.Run(() => RunLoopAsync(_lifetime.Token));
    }

    public ServerAvailabilityState State
    {
        get
        {
            lock (_sync)
                return _state;
        }
    }

    public bool IsChecking
    {
        get
        {
            lock (_sync)
                return _isChecking;
        }
    }

    public DateTimeOffset? LastChecked
    {
        get
        {
            lock (_sync)
                return _lastChecked;
        }
    }

    public DateTimeOffset? LastSuccess
    {
        get
        {
            lock (_sync)
                return _lastSuccess;
        }
    }

    /// <summary>Увеличивается при каждом подтверждённом восстановлении связи.</summary>
    public long RecoveryCount
    {
        get
        {
            lock (_sync)
                return _recoveryCount;
        }
    }

    public event Action? Changed;

    /// <summary>Связь восстановлена после сбоя: активным страницам пора повторить неудавшиеся загрузки.</summary>
    public event Action? Recovered;

    /// <summary>
    /// Любой обычный HTTP-ответ (кроме ошибок шлюза) доказывает, что сервер доступен.
    /// 502/503/504 могут прийти от прокси, когда само приложение за ним уже не работает.
    /// </summary>
    public void ReportResponse(HttpStatusCode statusCode)
    {
        if (statusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {
            MarkRecoveryPending();
            _ = RequestProbe(force: false);
            return;
        }

        MarkOnline();
    }

    /// <summary>Запрос не получил HTTP-ответа. Доступность подтвердит отдельная проверка.</summary>
    public void ReportTransportFailure()
    {
        MarkRecoveryPending();
        _ = RequestProbe(force: false);
    }

    private void MarkRecoveryPending()
    {
        lock (_sync)
        {
            if (!_disposed)
                _recoveryPending = true;
        }
    }

    /// <summary>Немедленная проверка. Одновременно для сервера выполняется только одна проверка.</summary>
    public Task CheckNowAsync(CancellationToken ct = default) => RequestProbe().WaitAsync(ct);

    /// <summary>Скрытая вкладка или свёрнутое окно не опрашиваются; при возвращении проверка идёт сразу.</summary>
    public void SetPaused(bool paused)
    {
        lock (_sync)
        {
            if (_disposed || _paused == paused)
                return;

            _paused = paused;
            if (!paused)
                _nextProbeAt = Now;
        }

        WakeLoop();
    }

    internal void UpdateAddress(Uri baseAddress)
    {
        HttpClient oldHttp;
        CancellationTokenSource oldProbeCancellation;

        lock (_sync)
        {
            if (_disposed)
                return;

            oldHttp = _probeHttp;
            _probeHttp = CreateProbeClient(baseAddress);

            oldProbeCancellation = _probeCancellation;
            _probeCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);

            _evidenceVersion++;
            _state = ServerAvailabilityState.Unknown;
            _lastChecked = null;
            _lastSuccess = null;
            _recoveryPending = false;
            _unavailableInterval = InitialUnavailableCheckInterval;
            _nextProbeAt = Now;
            _probeAgain = true;
        }

        CancelQuietly(oldProbeCancellation);
        oldProbeCancellation.Dispose();
        oldHttp.Dispose();

        _ = RequestProbe();
        WakeLoop();
        NotifyChanged();
    }

    public void Dispose()
    {
        HttpClient http;
        CancellationTokenSource probeCancellation;

        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            http = _probeHttp;
            probeCancellation = _probeCancellation;
        }

        CancelQuietly(_lifetime);
        CancelQuietly(probeCancellation);
        WakeLoop();
        http.Dispose();
    }

    private DateTimeOffset Now => _timeProvider.GetUtcNow();

    private static HttpClient CreateProbeClient(Uri baseAddress) =>
        new(new HttpClientHandler())
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };

    private async Task<bool> ProbeAsync(CancellationToken ct)
    {
        HttpClient http;
        lock (_sync)
            http = _probeHttp;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);

        try
        {
            // Уникальный параметр не даёт прокси и service worker ответить из кэша.
            // Заголовки Cache-Control не задаём: они вызвали бы CORS-preflight.
            using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/server/?_probe={Guid.NewGuid():N}");

            // Читаем и тело: в WebAssembly досрочное закрытие потока ответа отменяет fetch.
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);

            return response.StatusCode is not (HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Истёк короткий таймаут проверки.
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (ObjectDisposedException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private void MarkOnline()
    {
        var changed = false;
        var recovered = false;

        lock (_sync)
        {
            if (_disposed)
                return;

            var now = Now;
            changed = _state != ServerAvailabilityState.Online;
            recovered = _recoveryPending;
            _recoveryPending = false;
            if (recovered)
                _recoveryCount++;
            _evidenceVersion++;
            _state = ServerAvailabilityState.Online;
            _lastChecked = now;
            _lastSuccess = now;
            _unavailableInterval = InitialUnavailableCheckInterval;
            _nextProbeAt = now + OnlineCheckInterval;
        }

        WakeLoop();
        if (changed)
            NotifyChanged();
        if (recovered)
            NotifyRecovered();
    }

    private Task RequestProbe(bool force = true)
    {
        lock (_sync)
        {
            if (_disposed)
                return Task.CompletedTask;

            var running = _probeTask is { IsCompleted: false };
            if (force || !running)
                _probeAgain = true;

            if (!running)
                _probeTask = Task.Run(RunProbesAsync);

            return _probeTask!;
        }
    }

    private async Task RunProbesAsync()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _isChecking = true;
        }

        NotifyChanged();

        try
        {
            while (true)
            {
                CancellationToken ct;
                int evidenceVersion;

                lock (_sync)
                {
                    if (_disposed || !_probeAgain)
                        break;

                    _probeAgain = false;
                    ct = _probeCancellation.Token;
                    evidenceVersion = _evidenceVersion;
                }

                var reachable = false;
                var cancelled = false;

                try
                {
                    reachable = await _probe(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    cancelled = true;
                }
                catch
                {
                    reachable = false;
                }

                var stateChanged = false;
                var recovered = false;

                lock (_sync)
                {
                    if (_disposed)
                        break;

                    if (!cancelled)
                    {
                        var now = Now;
                        _lastChecked = now;

                        if (reachable)
                        {
                            stateChanged = _state != ServerAvailabilityState.Online;
                            recovered = _recoveryPending || _state == ServerAvailabilityState.Unavailable;
                            _recoveryPending = false;
                            if (recovered)
                                _recoveryCount++;
                            _evidenceVersion++;
                            _state = ServerAvailabilityState.Online;
                            _lastSuccess = now;
                            _unavailableInterval = InitialUnavailableCheckInterval;
                            _nextProbeAt = now + OnlineCheckInterval;
                        }
                        else if (evidenceVersion == _evidenceVersion)
                        {
                            // Более новый успешный ответ уже доказал, что сервер сейчас доступен.
                            stateChanged = _state != ServerAvailabilityState.Unavailable;
                            _state = ServerAvailabilityState.Unavailable;
                            _nextProbeAt = now + _unavailableInterval;
                            _unavailableInterval = Min(_unavailableInterval * 2, MaxUnavailableCheckInterval);
                        }
                        else
                        {
                            _nextProbeAt = now + (_state == ServerAvailabilityState.Online
                                ? OnlineCheckInterval
                                : _unavailableInterval);
                        }
                    }
                }

                WakeLoop();

                if (stateChanged)
                    NotifyChanged();
                if (recovered)
                    NotifyRecovered();
            }
        }
        finally
        {
            lock (_sync)
            {
                _isChecking = false;
                _probeTask = null;

                if (!_disposed && _probeAgain)
                    _probeTask = Task.Run(RunProbesAsync);
            }

            NotifyChanged();

            // Будим планировщик после того, как _probeTask уже сброшен: иначе он может
            // успеть увидеть ещё выполняющуюся проверку и уснуть до ручного нажатия.
            WakeLoop();
        }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TimeSpan delay;
                CancellationToken delayToken;

                lock (_sync)
                {
                    if (_disposed)
                        return;

                    _delayCancellation?.Cancel();
                    _delayCancellation?.Dispose();
                    _delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    delayToken = _delayCancellation.Token;

                    if (_paused || _probeTask is { IsCompleted: false })
                    {
                        delay = Timeout.InfiniteTimeSpan;
                    }
                    else
                    {
                        delay = _nextProbeAt - Now;
                        if (delay < TimeSpan.Zero)
                            delay = TimeSpan.Zero;
                    }
                }

                if (delay != TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(delay, delayToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        continue;
                    }
                }

                var due = false;
                lock (_sync)
                {
                    due = !_disposed && !_paused && _probeTask is null or { IsCompleted: true } && _nextProbeAt <= Now;
                }

                if (due)
                    await RequestProbe(force: false).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private void WakeLoop()
    {
        lock (_sync)
            CancelQuietly(_delayCancellation);
    }

    private static void CancelQuietly(CancellationTokenSource? cts)
    {
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void NotifyChanged() => Changed?.Invoke();

    private void NotifyRecovered() => Recovered?.Invoke();

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left <= right ? left : right;
}
