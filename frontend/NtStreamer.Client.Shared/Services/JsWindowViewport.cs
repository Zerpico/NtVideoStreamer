using Microsoft.JSInterop;

namespace NtStreamer.Client.Shared.Services;

/// <summary>Браузерная реализация <see cref="IWindowViewport"/> поверх события resize.</summary>
public sealed class JsWindowViewport : IWindowViewport, IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private IJSObjectReference? _module;
    private IJSObjectReference? _observer;
    private DotNetObjectReference<JsWindowViewport>? _self;

    public JsWindowViewport(IJSRuntime js) => _js = js;

    public int Width { get; private set; } = int.MaxValue;

    public event Action<int>? WidthChanged;

    public async ValueTask StartAsync()
    {
        if (_module is not null)
            return;

        _self = DotNetObjectReference.Create(this);
        _module = await _js.InvokeAsync<IJSObjectReference>("import", "./_content/NtStreamer.Client.Shared/viewport.js");
        _observer = await _module.InvokeAsync<IJSObjectReference>("observeWidth", _self);
        Width = await _observer.InvokeAsync<int>("width");
    }

    [JSInvokable]
    public void OnWidthChanged(int width)
    {
        Width = width;
        WidthChanged?.Invoke(width);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_observer is not null)
            {
                await _observer.InvokeVoidAsync("dispose");
                await _observer.DisposeAsync();
            }

            if (_module is not null)
                await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // Окно уже закрыто - снимать подписку негде.
        }

        _self?.Dispose();
    }
}
