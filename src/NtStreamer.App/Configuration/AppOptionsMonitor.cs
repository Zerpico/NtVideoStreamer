using Microsoft.Extensions.Options;
using NtStreamer.Application.Configuration;

namespace NtStreamer.App.Configuration;

internal sealed class AppOptionsMonitor<T> : IOptionsMonitor<T> where T : class, new()
{
    private readonly IAppConfigurationControlProvider<T> _provider;
    private readonly List<Action<T, string?>> _listeners = new();

    public AppOptionsMonitor(IAppConfigurationControlProvider<T> provider)
    {
        _provider = provider;
        _provider.OnUpdated += (_, cfg) =>
        {
            lock (_listeners)
                foreach (var l in _listeners.ToArray())
                    l(cfg, null);
        };
    }

    public T CurrentValue => _provider.Current;
    public T Get(string? name) => CurrentValue;

    public IDisposable OnChange(Action<T, string?> listener)
    {
        lock (_listeners) _listeners.Add(listener);
        return new Unsubscriber(() => { lock (_listeners) _listeners.Remove(listener); });
    }

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}