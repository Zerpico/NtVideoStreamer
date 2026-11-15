using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using NtStreamer.SDK.Realtime;

namespace FrontendShared.Tests;

public sealed class ChannelRealtimeClientTests
{
    [Fact]
    public async Task Subscribe_RetriesInitialConnectionAndNotifiesAfterReconnect()
    {
        var failedConnection = new FakeRealtimeHubConnection { StartFailuresRemaining = 1 };
        var connectedConnection = new FakeRealtimeHubConnection();
        Uri? hubUri = null;
        var connections = new Queue<FakeRealtimeHubConnection>([failedConnection, connectedConnection]);
        using var client = new ChannelRealtimeClient(
            new Uri("http://localhost:8080"),
            uri =>
            {
                hubUri = uri;
                return connections.Dequeue();
            },
            _ => TimeSpan.Zero);
        var changeReceived = new TaskCompletionSource<ChannelChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        IDisposable subscription = await client.SubscribeAsync(
            change => changeReceived.TrySetResult(change),
            () => reconnected.TrySetResult());
        await connectedConnection.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        hubUri.Should().Be(new Uri("http://localhost:8080/hubs/channels"));
        failedConnection.StartCount.Should().Be(1);
        connectedConnection.StartCount.Should().Be(1);

        var change = new ChannelChangedEvent { Kind = ChannelChangeKind.Updated, Path = "cam" };
        connectedConnection.Emit(change);
        (await changeReceived.Task.WaitAsync(TimeSpan.FromSeconds(2))).Path.Should().Be("cam");

        await connectedConnection.RaiseReconnectingAsync(new IOException("temporary disconnect"));
        await connectedConnection.RaiseReconnectedAsync();
        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(2));

        subscription.Dispose();
        await connectedConnection.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        connectedConnection.StopCount.Should().Be(1);
    }

    private sealed class FakeRealtimeHubConnection : IRealtimeHubConnection
    {
        private readonly Dictionary<string, Action<object>> _handlers = new(StringComparer.Ordinal);

        public HubConnectionState State { get; private set; } = HubConnectionState.Disconnected;

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public int StartFailuresRemaining { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event Func<Exception?, Task>? Reconnecting;

        public event Func<string?, Task>? Reconnected;

        public event Func<Exception?, Task>? Closed;

        public IDisposable On<T>(string methodName, Action<T> handler)
        {
            _handlers[methodName] = value => handler((T)value);
            return new DelegateDisposable(() => _handlers.Remove(methodName));
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            if (StartFailuresRemaining > 0)
            {
                StartFailuresRemaining--;
                throw new IOException("Connection unavailable");
            }

            State = HubConnectionState.Connected;
            Started.TrySetResult();
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            StopCount++;
            State = HubConnectionState.Disconnected;
            Stopped.TrySetResult();
            return Task.CompletedTask;
        }

        public Task<TResult> InvokeAsync<TResult>(string methodName, object? argument, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Channel changes do not invoke hub methods.");

        public Task InvokeAsync(string methodName, object? argument, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Channel changes do not invoke hub methods.");

        public async Task RaiseReconnectingAsync(Exception? exception)
        {
            State = HubConnectionState.Reconnecting;
            if (Reconnecting is not null)
                await Reconnecting(exception);
        }

        public async Task RaiseReconnectedAsync()
        {
            State = HubConnectionState.Connected;
            if (Reconnected is not null)
                await Reconnected("new-connection");
        }

        public async Task RaiseClosedAsync(Exception? exception)
        {
            State = HubConnectionState.Disconnected;
            if (Closed is not null)
                await Closed(exception);
        }

        public void Emit(ChannelChangedEvent change) =>
            _handlers[nameof(IChannelsClient.ChannelChanged)]?.Invoke(change);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class DelegateDisposable(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
