using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.SDK.Serialization;

namespace NtStreamer.SDK.Realtime;

internal interface IRealtimeHubConnection : IAsyncDisposable
{
    HubConnectionState State { get; }
    event Func<Exception?, Task>? Reconnecting;
    event Func<string?, Task>? Reconnected;
    event Func<Exception?, Task>? Closed;
    IDisposable On<T>(string methodName, Action<T> handler);
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync();
    Task<TResult> InvokeAsync<TResult>(string methodName, object? argument, CancellationToken cancellationToken);
    Task InvokeAsync(string methodName, object? argument, CancellationToken cancellationToken);
}

internal sealed class SignalRRealtimeHubConnection : IRealtimeHubConnection
{
    private readonly HubConnection _connection;

    public SignalRRealtimeHubConnection(Uri uri)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl(uri)
            .AddJsonProtocol(options => NtStreamerJsonOptions.Configure(options.PayloadSerializerOptions))
            .WithAutomaticReconnect(new RealtimeRetryPolicy())
            .Build();
    }

    public HubConnectionState State => _connection.State;

    public event Func<Exception?, Task>? Reconnecting
    {
        add => _connection.Reconnecting += value;
        remove => _connection.Reconnecting -= value;
    }

    public event Func<string?, Task>? Reconnected
    {
        add => _connection.Reconnected += value;
        remove => _connection.Reconnected -= value;
    }

    public event Func<Exception?, Task>? Closed
    {
        add => _connection.Closed += value;
        remove => _connection.Closed -= value;
    }

    public IDisposable On<T>(string methodName, Action<T> handler) => _connection.On(methodName, handler);
    public Task StartAsync(CancellationToken cancellationToken) => _connection.StartAsync(cancellationToken);
    public Task StopAsync() => _connection.StopAsync();

    public Task<TResult> InvokeAsync<TResult>(string methodName, object? argument, CancellationToken cancellationToken) =>
        _connection.InvokeAsync<TResult>(methodName, argument, cancellationToken);

    public Task InvokeAsync(string methodName, object? argument, CancellationToken cancellationToken) =>
        _connection.InvokeAsync(methodName, argument, cancellationToken);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
