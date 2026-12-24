using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;

namespace NtStreamer.Http.Infrastructure;

/// <summary>Прерывает realtime-соединения до ожидания завершения HTTP-запросов.</summary>
internal sealed class SignalRConnectionRegistry : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, HubCallerContext> _connections = new();
    private readonly CancellationTokenRegistration _stoppingRegistration;
    private bool _stopping;

    public SignalRConnectionRegistry(IHostApplicationLifetime lifetime)
    {
        _stoppingRegistration = lifetime.ApplicationStopping.Register(AbortAll);
    }

    public void Add(HubCallerContext context)
    {
        lock (_gate)
        {
            if (!_stopping)
            {
                _connections[context.ConnectionId] = context;
                return;
            }
        }

        // Соединение могло подключиться одновременно с остановкой хоста.
        context.Abort();
    }

    public void Remove(string connectionId)
    {
        lock (_gate)
            _connections.Remove(connectionId);
    }

    private void AbortAll()
    {
        HubCallerContext[] connections;
        lock (_gate)
        {
            _stopping = true;
            connections = _connections.Values.ToArray();
            _connections.Clear();
        }

        // Abort вызывается вне блокировки: отключение запускает очистку соединения.
        foreach (HubCallerContext connection in connections)
            connection.Abort();
    }

    public void Dispose() => _stoppingRegistration.Dispose();
}
