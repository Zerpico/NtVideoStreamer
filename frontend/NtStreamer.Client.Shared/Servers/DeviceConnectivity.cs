using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace NtStreamer.Client.Shared.Servers;

/// <summary>
/// Сеть устройства и видимость интерфейса. Служит только сигналом для проверки серверов:
/// состояние "онлайн" у устройства не доказывает доступность конкретного сервера.
/// </summary>
public sealed class DeviceConnectivity : IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private readonly ServerCatalog _catalog;
    private readonly ILogger<DeviceConnectivity> _logger;
    private readonly object _sync = new();

    private IJSObjectReference? _module;
    private DotNetObjectReference<DeviceConnectivity>? _self;
    private bool _started;
    private bool _disposed;
    private bool _isOnline = true;
    private bool _isVisible = true;

    public DeviceConnectivity(IJSRuntime js, ServerCatalog catalog, ILogger<DeviceConnectivity> logger)
    {
        _js = js;
        _catalog = catalog;
        _logger = logger;
    }

    public bool IsOnline
    {
        get
        {
            lock (_sync)
                return _isOnline;
        }
    }

    public bool IsVisible
    {
        get
        {
            lock (_sync)
                return _isVisible;
        }
    }

    public event Action? Changed;

    /// <summary>Вызывать после первого рендера: до запуска Blazor JavaScript ещё не доступен.</summary>
    public async ValueTask StartAsync()
    {
        lock (_sync)
        {
            if (_started || _disposed)
                return;
            _started = true;
        }

        _catalog.Changed += OnCatalogChanged;

        try
        {
            _module = await _js.InvokeAsync<IJSObjectReference>(
                "import",
                "./_content/NtStreamer.Client.Shared/js/connectivity.js");
            _self = DotNetObjectReference.Create(this);
            await _module.InvokeVoidAsync("subscribe", _self);
        }
        catch (Exception e) when (e is JSException or InvalidOperationException or NotSupportedException)
        {
            // Без JS-сигналов сервис доступности продолжает работать по таймеру.
            _logger.LogWarning(e, "Не удалось подписаться на события сети и видимости браузера.");
        }
    }

    [JSInvokable]
    public void OnSignal(bool isOnline, bool isVisible)
    {
        bool onlineChanged;
        bool visibleChanged;
        bool becameVisible;

        lock (_sync)
        {
            if (_disposed)
                return;

            onlineChanged = _isOnline != isOnline;
            visibleChanged = _isVisible != isVisible;
            becameVisible = !_isVisible && isVisible;
            _isOnline = isOnline;
            _isVisible = isVisible;
        }

        if (!onlineChanged && !visibleChanged)
            return;

        ApplyPausedState();

        // Восстановление сети и возвращение к приложению - повод проверить все серверы сразу.
        // Пока интерфейс скрыт, проверки не запускаем: они начнутся при возвращении.
        if (isVisible && (becameVisible || onlineChanged))
        {
            foreach (var server in _catalog.Servers)
                _ = server.Availability.CheckNowAsync();
        }

        Changed?.Invoke();
    }

    private void ApplyPausedState()
    {
        var paused = !IsVisible;
        foreach (var server in _catalog.Servers)
            server.Availability.SetPaused(paused);
    }

    private void OnCatalogChanged() => ApplyPausedState();

    public async ValueTask DisposeAsync()
    {
        IJSObjectReference? module;
        DotNetObjectReference<DeviceConnectivity>? self;

        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            module = _module;
            self = _self;
            _module = null;
            _self = null;
        }

        _catalog.Changed -= OnCatalogChanged;

        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("unsubscribe");
                await module.DisposeAsync();
            }
            catch (Exception e) when (e is JSException or ObjectDisposedException or InvalidOperationException)
            {
                _logger.LogDebug(e, "Не удалось отписаться от событий браузера при завершении.");
            }
        }

        self?.Dispose();
    }
}
